using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Zydis.Generator.Core.DecoderTree;
using Zydis.Generator.Enums;

namespace Zydis.Generator.Core.Definitions.Builder;

/// <summary>
/// Whether a syntax writes the size of the memory operand of a row, or the operand size of a row without one.
/// </summary>
internal enum SizeDecision
{
    /// <summary>
    /// The syntax writes no size: the text of the row or a prefix keyword fixes the size of its memory operand, or for
    /// a row without one its operand size.
    /// </summary>
    Implied,

    /// <summary>
    /// In at least one machine mode of the row, a form prints the same text with a memory operand of another size.
    /// </summary>
    Needed,

    /// <summary>
    /// The text needs the size where a prefix changes the operand size from the default operand size of the mode.
    /// </summary>
    Defaulted
}

/// <summary>
/// A name of a row in a syntax, with the size whose letters the placeholder of its template writes in it, or null
/// where the name carries no letters of a size.
/// </summary>
internal readonly record struct RowName(int? Size, string Name);

/// <summary>
/// Derives for each row of the definition tables and each row of <c>syntaxes.json</c> what the formatter of the syntax
/// needs beyond the mnemonic and the operands to tell the row apart.
/// </summary>
internal sealed class FormatterFormRegistry
{
    // The table operand_size_map of ZydisSetEffectiveOperandWidth in zydis (src/Decoder.c), by OperandSizeMap. Its
    // eight columns are the prefix states: the 16-bit and the 32-bit mode without and with 66H, and the 64-bit mode
    // without a prefix, with 66H, with REX.W and with 66H and REX.W.
    private static readonly int[][] OperandSizeMaps =
    [
        [16, 32, 32, 16, 32, 16, 64, 64],
        [16, 32, 32, 16, 32, 16, 64, 64],
        [16, 16, 32, 32, 32, 32, 64, 64],
        [16, 32, 32, 16, 32, 16, 32, 32],
        [16, 32, 32, 16, 64, 16, 64, 64],
        [16, 32, 32, 16, 64, 64, 64, 64],
        [32, 32, 32, 32, 32, 32, 64, 64],
        [32, 32, 32, 32, 64, 64, 64, 64]
    ];

    private static readonly PrefixState[] States =
    [
        new(16, false, false),
        new(16, true, false),
        new(32, false, false),
        new(32, true, false),
        new(64, false, false),
        new(64, true, false),
        new(64, false, true),
        new(64, true, true)
    ];

    // InstructionDefinitionTableComparer leaves out the encoding, since the registry keeps one set of rows per table,
    // and the sets of this class hold the rows of all tables.
    private static readonly Comparer<InstructionDefinition> RowComparer = Comparer<InstructionDefinition>.Create(
        (x, y) => x.Encoding != y.Encoding
            ? x.Encoding.CompareTo(y.Encoding)
            : InstructionDefinitionTableComparer.Instance.Compare(x, y));

    private readonly Dictionary<Syntax, SortedDictionary<InstructionDefinition, SizeDecision>> _decisions = [];
    private readonly Dictionary<Syntax, SortedSet<InstructionDefinition>> _operandSizeFlags = [];
    private readonly Dictionary<Syntax, SortedSet<InstructionDefinition>> _rexWFlags = [];
    private readonly Dictionary<Syntax, SortedDictionary<InstructionDefinition, NameTemplate>> _templates = [];
    private readonly Dictionary<Syntax, SortedDictionary<InstructionDefinition, IReadOnlyList<RowName>>> _names = [];

    public void Initialize(DefinitionRegistry definitions, IEnumerable<SyntaxDefinition> syntaxes)
    {
        var rows = Enum.GetValues<InstructionEncoding>().SelectMany(definitions.GetRows).ToList();
        var instances = rows.SelectMany(row => CreateInstances(row.Row, row.Definitions)).ToList();
        var syntaxRows = syntaxes.ToDictionary(syntax => syntax.Syntax);

        // A syntax with a parent reads the decisions of its parent, so the syntaxes without one come first.
        foreach (var syntax in syntaxRows.Values.OrderBy(syntax => syntax.Parent is not null))
        {
            var parent = syntax.Parent is { } parentSyntax ? syntaxRows[parentSyntax] : null;
            var keywords = syntax.PrefixKeywords ?? parent?.PrefixKeywords;
            var templates = new Dictionary<InstructionDefinition, NameTemplate?>(ReferenceEqualityComparer.Instance);
            foreach (var (row, _) in rows)
            {
                templates.Add(row, GetTemplate(row, syntax, parent));
            }

            // 1. The text of each instance holds the name of the row in the syntax, without the letters of a
            //    placeholder of the source mem.
            var syntaxInstances = instances
                .SelectMany(instance => GetAddressSizes(templates[instance.Row], instance.State.Mode)
                    .Select(addressSize => new SyntaxInstance(instance, addressSize,
                        GetText(instance, templates[instance.Row], addressSize))))
                .ToList();

            // 2. The size decision, which a syntax with a parent takes from its parent.
            var decisions = parent is null
                ? GetDecisions(syntaxInstances)
                : new SortedDictionary<InstructionDefinition, SizeDecision>(_decisions[parent.Syntax], RowComparer);

            // 3. and 4. The rows whose text stays the same under a 66H prefix that changes what they do.
            var silentRows = GetSilentRows(syntaxInstances,
                instance => GetSyntaxText(instance, syntax, syntax.TypecastSizes ?? parent?.TypecastSizes, decisions,
                    templates[instance.Instance.Row]));

            // 5. A syntax that derives letters writes the operand size of a silent row as a letter, except where the
            //    row has a memory or a relative operand.
            var operandSizeFlags = new SortedSet<InstructionDefinition>(RowComparer);
            foreach (var row in silentRows)
            {
                if (syntax.DeriveSizeLetters && GetMemoryOperand(row) is null &&
                    !GetVisibleOperands(row).Any(operand => operand.Type is OperandType.REL))
                {
                    decisions[row] = SizeDecision.Defaulted;
                }
                else if (keywords is not null)
                {
                    operandSizeFlags.Add(row);
                }
            }

            // 7. The flags that the annotation sets by hand, for the syntax that it names alone.
            var rexWFlags = new SortedSet<InstructionDefinition>(RowComparer);
            foreach (var (row, _) in rows)
            {
                var annotation = row.GetAnnotation<AnnotationSyntax>();
                foreach (var keyword in annotation?.Keywords?.GetValueOrDefault(syntax.Syntax) ?? [])
                {
                    if (keywords is null)
                    {
                        throw new InvalidDataException(
                            $"Definition '{row.Mnemonic}' (opcode 0x{row.Opcode:X2}) sets the keyword {keyword} " +
                            $"for the syntax {syntax.Syntax}, which has no prefix keywords.");
                    }

                    (keyword is SyntaxKeyword.Osz ? operandSizeFlags : rexWFlags).Add(row);
                }

                if (annotation?.OperandOrder?.ContainsKey(syntax.Syntax) is true && syntax.OperandOrder is null)
                {
                    throw new InvalidDataException(
                        $"Definition '{row.Mnemonic}' (opcode 0x{row.Opcode:X2}) sets the operand order for the " +
                        $"syntax {syntax.Syntax}, which has no operand order of its own.");
                }

                // The formatter takes the default operand size of a form from its machine mode, so a name or a
                // keyword at the default operand size needs the map to agree with the mode.
                var map = OperandSizeMaps[(int)row.OpsizeMap];
                if ((decisions.GetValueOrDefault(row) is SizeDecision.Defaulted ||
                     templates[row]?.Source is SizeSource.PrefixOsz || operandSizeFlags.Contains(row) ||
                     rexWFlags.Contains(row)) && (map[0] != 16 || map[2] != 32))
                {
                    throw new InvalidDataException(
                        $"Definition '{row.Mnemonic}' (opcode 0x{row.Opcode:X2}) depends on the default operand " +
                        $"size in the syntax {syntax.Syntax}, and its operand-size map gives another one than the " +
                        "machine mode.");
                }
            }

            // 6. A syntax that derives letters gives each row without a name of its own the template
            //    <mnemonic>{sz} where such a row of its mnemonic writes a size.
            if (syntax.DeriveSizeLetters)
            {
                var derivedRows = rows
                    .Where(row => templates[row.Row] is null)
                    .GroupBy(row => row.Row.Mnemonic, StringComparer.Ordinal)
                    .Where(group => group.Any(row => decisions.ContainsKey(row.Row)))
                    .SelectMany(group => group);

                foreach (var (row, _) in derivedRows)
                {
                    templates[row] = NameTemplate.Parse($"{row.Mnemonic}{{sz}}", syntax, row);
                }
            }

            if (parent is null)
            {
                _decisions.Add(syntax.Syntax, decisions);
            }

            if (keywords is not null)
            {
                _operandSizeFlags.Add(syntax.Syntax, operandSizeFlags);
                _rexWFlags.Add(syntax.Syntax, rexWFlags);
            }

            var syntaxTemplates = new SortedDictionary<InstructionDefinition, NameTemplate>(RowComparer);
            foreach (var (row, template) in templates)
            {
                if (template is not null)
                {
                    syntaxTemplates.Add(row, template);
                }
            }

            _templates.Add(syntax.Syntax, syntaxTemplates);
            _names.Add(syntax.Syntax, GetNames(syntaxInstances, templates, decisions, operandSizeFlags, rexWFlags));
        }
    }

    /// <summary>
    /// Whether the operand-size map of the row gives 64 bits in 64-bit mode without a prefix.
    /// </summary>
    public static bool HasDefaultOperandSize64(InstructionDefinition row)
    {
        return OperandSizeMaps[(int)row.OpsizeMap][4] is 64;
    }

    /// <summary>
    /// The name template of the row in the syntax, or null where the syntax prints the mnemonic of the row.
    /// </summary>
    public NameTemplate? GetTemplate(Syntax syntax, InstructionDefinition row)
    {
        return _templates[syntax].GetValueOrDefault(row);
    }

    /// <summary>
    /// The distinct names of the row in the syntax at its instances.
    /// </summary>
    public IReadOnlyList<RowName> GetNames(Syntax syntax, InstructionDefinition row)
    {
        return _names[syntax][row];
    }

    public SizeDecision GetSizeDecision(Syntax syntax, InstructionDefinition row)
    {
        return _decisions[syntax].GetValueOrDefault(row);
    }

    /// <summary>
    /// Whether the syntax prints a keyword for a 66H prefix that changes what the row does while its text stays the
    /// same.
    /// </summary>
    public bool HasOperandSizeFlag(Syntax syntax, InstructionDefinition row)
    {
        return _operandSizeFlags[syntax].Contains(row);
    }

    /// <summary>
    /// Whether the syntax prints a keyword for a REX.W prefix of the row.
    /// </summary>
    public bool HasRexWFlag(Syntax syntax, InstructionDefinition row)
    {
        return _rexWFlags[syntax].Contains(row);
    }

    /// <summary>
    /// Whether the syntax has prefix keywords, its own or those of its parent, and so the flags of a row.
    /// </summary>
    public bool HasKeywords(Syntax syntax)
    {
        return _operandSizeFlags.ContainsKey(syntax);
    }

    private static NameTemplate? GetTemplate(InstructionDefinition row, SyntaxDefinition syntax,
        SyntaxDefinition? parent)
    {
        var names = row.GetAnnotation<AnnotationSyntax>()?.Names;
        if (names?.GetValueOrDefault(syntax.Syntax) is { } name)
        {
            return NameTemplate.Parse(name, syntax, row);
        }

        // A template from the parent keeps the letters of the parent.
        return parent is not null && names?.GetValueOrDefault(parent.Syntax) is { } parentName
            ? NameTemplate.Parse(parentName, parent, row)
            : null;
    }

    private static int?[] GetAddressSizes(NameTemplate? template, int mode)
    {
        if (template?.Source is not SizeSource.Asz)
        {
            return [null];
        }

        // The default address size of the mode first, then the one that 67H selects.
        return mode switch
        {
            16 => [16, 32],
            32 => [32, 16],
            _ => [64, 32]
        };
    }

    private static string GetText(Instance instance, NameTemplate? template, int? addressSize)
    {
        var name = template is null
            ? instance.Row.Mnemonic
            : Expand(template, instance.Row,
                GetPlaceholderSize(template, instance, addressSize, instance.OperandSize, null));
        var table = instance.Row.Encoding is InstructionEncoding.MVEX ? "mvex" : "x86";

        return $"{table} {instance.State.Mode} {name}{instance.Operands}";
    }

    // The size whose letters the placeholder of the template writes at the instance, or null for none.
    private static int? GetPlaceholderSize(NameTemplate template, Instance instance, int? addressSize,
        int operandSize, int? memorySize)
    {
        return template.Source switch
        {
            SizeSource.Asz => addressSize,
            SizeSource.Mem => memorySize,
            SizeSource.Osz => operandSize,
            SizeSource.PrefixOsz when operandSize != instance.DefaultOperandSize => operandSize,
            _ => null
        };
    }

    // The name with the letters that the set of its placeholder holds for the size, or with none for no size.
    private static string Expand(NameTemplate template, InstructionDefinition row, int? size)
    {
        return template.Prefix + (size is { } value ? GetLetters(template, row, value) : "") + template.Suffix;
    }

    private static string GetLetters(NameTemplate template, InstructionDefinition row, int size)
    {
        var set = template.Set ?? (template.Source is SizeSource.Mem ? GetMemorySet(row) : "general");
        if (!template.Origin.SizeLetters.TryGetValue(set, out var letters))
        {
            throw new InvalidDataException(
                $"Definition '{row.Mnemonic}' (opcode 0x{row.Opcode:X2}) has the {template.Origin.Syntax} name " +
                $"'{template.Text}', whose placeholder reads the set '{set}', which the syntax lacks.");
        }

        // A set holds letters for the sizes that the syntax spells by a letter, so a size without one is no error.
        return letters.GetValueOrDefault(size) ?? "";
    }

    // The set of letters that a placeholder of the source mem reads where its template names none.
    private static string GetMemorySet(InstructionDefinition row)
    {
        var operand = GetMemoryOperand(row);
        if (operand is null)
        {
            return "general";
        }

        if (row.MetaInfo.Category is "X87_ALU")
        {
            return operand.ElementType switch
            {
                ElementType.FLOAT32 or ElementType.FLOAT64 or ElementType.FLOAT80 => "x87_real",
                ElementType.INT16 or ElementType.INT32 or ElementType.INT64 => "x87_integer",
                _ => "general"
            };
        }

        return operand.Width32 is 0 or >= 16 ? "vector" : "general";
    }

    private static SortedDictionary<InstructionDefinition, IReadOnlyList<RowName>> GetNames(
        List<SyntaxInstance> syntaxInstances, Dictionary<InstructionDefinition, NameTemplate?> templates,
        SortedDictionary<InstructionDefinition, SizeDecision> decisions,
        SortedSet<InstructionDefinition> operandSizeFlags, SortedSet<InstructionDefinition> rexWFlags)
    {
        var names = new SortedDictionary<InstructionDefinition, IReadOnlyList<RowName>>(RowComparer);
        foreach (var group in syntaxInstances.GroupBy(instance => instance.Instance.Row))
        {
            var row = group.Key;
            names.Add(row, templates[row] is { } template
                ? [.. group.Select(instance => GetName(instance, template, decisions.GetValueOrDefault(row),
                    operandSizeFlags.Contains(row), rexWFlags.Contains(row))).Distinct()]
                : [new RowName(null, row.Mnemonic)]);
        }

        return names;
    }

    // A keyword stands for its prefix, so an instance under a prefix that the syntax prints as a keyword takes the
    // name of the instance without the prefix.
    private static RowName GetName(SyntaxInstance syntaxInstance, NameTemplate template, SizeDecision decision,
        bool hasOperandSizeFlag, bool hasRexWFlag)
    {
        var instance = syntaxInstance.Instance;
        var isKeyword = (hasOperandSizeFlag && instance.State.Has66 && !instance.State.HasRexW) ||
                        (hasRexWFlag && instance.State.HasRexW);
        var operandSize = isKeyword ? instance.DefaultOperandSize : instance.OperandSize;

        // The size of the memory operand counts where the text writes it.
        var memorySize = decision is SizeDecision.Needed ||
                         (decision is SizeDecision.Defaulted && operandSize != instance.DefaultOperandSize)
            ? GetMemorySize(instance, operandSize)
            : null;
        var size = GetPlaceholderSize(template, instance, syntaxInstance.AddressSize, operandSize, memorySize);

        return new RowName(size, Expand(template, instance.Row, size));
    }

    // The size of the memory operand at an operand size, or the operand size of a form without a memory operand.
    private static int? GetMemorySize(Instance instance, int operandSize)
    {
        if (GetMemoryOperand(instance.Row) is not { } operand)
        {
            return operandSize;
        }

        var width = GetWidth(operand, operandSize);
        return operandSize != instance.OperandSize && width is not 0 ? width * 8 : instance.MemorySize;
    }

    private static SortedDictionary<InstructionDefinition, SizeDecision> GetDecisions(
        List<SyntaxInstance> syntaxInstances)
    {
        var decisions = new SortedDictionary<InstructionDefinition, SizeDecision>(RowComparer);

        var neededRows = syntaxInstances
            .Where(instance => instance.Instance.MemorySize is not null)
            .GroupBy(instance => instance.Text)
            .Where(group => group.Select(instance => instance.Instance.MemorySize).Distinct().Count() > 1)
            .SelectMany(group => group.Select(instance => instance.Instance.Row));

        foreach (var row in neededRows)
        {
            // GNU as reads the text without a size at the default operand size of the mode, which is 64 bits in
            // 64-bit mode for these rows.
            var operand = GetMemoryOperand(row)!;
            var followsOperandSize = operand.Width16 != operand.Width32 || operand.Width32 != operand.Width64;
            decisions[row] = followsOperandSize && HasDefaultOperandSize64(row)
                ? SizeDecision.Defaulted
                : SizeDecision.Needed;
        }

        return decisions;
    }

    // The text of the syntax holds the size of the memory operand where the syntax writes it.
    private static string GetSyntaxText(SyntaxInstance instance, SyntaxDefinition syntax,
        IReadOnlyList<int>? typecastSizes, SortedDictionary<InstructionDefinition, SizeDecision> decisions,
        NameTemplate? template)
    {
        var row = instance.Instance.Row;
        if (instance.Instance.MemorySize is not { } size || !decisions.ContainsKey(row))
        {
            return instance.Text;
        }

        var written = typecastSizes is not null
            ? typecastSizes.Contains(size)
            : syntax.DeriveSizeLetters && template is null &&
              syntax.SizeLetters.GetValueOrDefault(GetMemorySet(row))?.ContainsKey(size) is true;

        return written ? $"{instance.Text} {size}" : instance.Text;
    }

    private static SortedSet<InstructionDefinition> GetSilentRows(List<SyntaxInstance> instances,
        Func<SyntaxInstance, string> getSyntaxText)
    {
        var withoutPrefix = instances
            .Where(instance => !instance.Instance.State.Has66 && !instance.Instance.State.HasRexW)
            .ToLookup(getSyntaxText);

        var silentRows = new SortedSet<InstructionDefinition>(RowComparer);
        foreach (var instance in instances.Where(i => i.Instance.State.Has66 && !i.Instance.State.HasRexW))
        {
            var changesSilently = withoutPrefix[getSyntaxText(instance)].Any(other =>
                other.Instance.OperandSize != instance.Instance.OperandSize &&
                (ReferenceEquals(other.Instance.Row, instance.Instance.Row)
                    ? HasOperandThatFollows(instance.Instance.Row, other.Instance.OperandSize,
                        instance.Instance.OperandSize)
                    : AreSplitByOperandSize(instance.Instance.OperandSizeFilters,
                        other.Instance.OperandSizeFilters)));

            if (changesSilently)
            {
                silentRows.Add(instance.Instance.Row);
            }
        }

        return silentRows;
    }

    // Hidden operands count, since they carry what a 66H prefix changes on the stack and in the registers.
    private static bool HasOperandThatFollows(InstructionDefinition row, int operandSize, int otherOperandSize)
    {
        return (row.Operands ?? []).Any(operand =>
            GetWidth(operand, operandSize) != GetWidth(operand, otherOperandSize) ||
            GetClass(operand, operandSize) != GetClass(operand, otherOperandSize));
    }

    private static bool AreSplitByOperandSize(HashSet<DecisionNodeIndex?> values,
        HashSet<DecisionNodeIndex?> otherValues)
    {
        return !values.Contains(null) && !otherValues.Contains(null) && !values.SetEquals(otherValues);
    }

    private static IEnumerable<Instance> CreateInstances(InstructionDefinition row,
        IReadOnlyList<InstructionDefinition> definitions)
    {
        var visibleOperands = GetVisibleOperands(row).ToList();

        var memoryOperands = visibleOperands.Where(IsMemoryOperand).ToList();
        if (memoryOperands.Count > 1)
        {
            throw new InvalidDataException(
                $"Definition '{row.Mnemonic}' (opcode 0x{row.Opcode:X2}) has two visible memory operands, but the " +
                "form table holds one size decision per row.");
        }

        var memoryOperand = memoryOperands.FirstOrDefault();
        HashSet<DecisionNodeIndex?> operandSizeFilters = [.. definitions
            .Select(definition => definition.GetDecisionNodeIndex(OperandSizeNode.NodeDefinition.Instance))];
        var hasInstance = false;

        foreach (var definition in definitions)
        {
            for (var column = 0; column < States.Length; ++column)
            {
                var state = States[column];
                if (!Admits(definition, state, OperandSizeMaps[0][column]))
                {
                    continue;
                }

                hasInstance = true;
                var map = OperandSizeMaps[(int)row.OpsizeMap];
                var operandSize = map[column];
                var defaultOperandSize = map[state.Mode switch { 16 => 0, 32 => 2, _ => 4 }];
                var operands = string.Concat(visibleOperands.Select(operand => " " + GetClass(operand, operandSize)));

                Instance Create(string text, int? memorySize)
                {
                    return new Instance(row, operandSizeFilters, state, operandSize, defaultOperandSize, text,
                        memorySize);
                }

                if (memoryOperand is null)
                {
                    yield return Create(operands, null);
                    continue;
                }

                var width = GetWidth(memoryOperand, operandSize);
                if (width is not 0)
                {
                    yield return Create(operands, width * 8);
                    continue;
                }

                if (row.Evex is { TupleType: EvexTupleType.FV or EvexTupleType.HV or EvexTupleType.QUARTER } evex)
                {
                    var size = GetVectorLength(definition) / evex.TupleType switch
                    {
                        EvexTupleType.FV => 1,
                        EvexTupleType.HV => 2,
                        _ => 4
                    };

                    yield return Create(operands, size);

                    if (evex.Functionality is EvexFunctionality.BC)
                    {
                        var elementSize = GetElementSize(evex.ElementSize);
                        yield return Create($"{operands} 1to{size / elementSize}", elementSize);
                    }

                    continue;
                }

                // A decorator names the conversion of an MVEX memory operand, and a tile operand has no size, so each
                // counts as one size, which differs from each size in bits.
                if (row.Encoding is InstructionEncoding.MVEX || row.MetaInfo.Category is "AMX_TILE")
                {
                    yield return Create(operands, 0);
                    continue;
                }

                throw new InvalidDataException(
                    $"Definition '{row.Mnemonic}' (opcode 0x{definition.Opcode:X2}) has a memory operand without a " +
                    "width, and no rule gives it a size.");
            }
        }

        // The states carry REX.W in the 64-bit mode alone, while the decoder also reads W from a VEX, EVEX or XOP
        // prefix in 16-bit and 32-bit code, so a row that needs W=1 there has no instance to decide it.
        if (!hasInstance)
        {
            throw new InvalidDataException(
                $"Definition '{row.Mnemonic}' (opcode 0x{row.Opcode:X2}) admits none of the prefix states, so no " +
                "instance decides its row.");
        }
    }

    // The formatter prints the write mask as a decorator, and leaves k0 out.
    private static IEnumerable<InstructionOperand> GetVisibleOperands(InstructionDefinition row)
    {
        return (row.Operands ?? []).Where(operand =>
            operand.Visibility is not OperandVisibility.Hidden && operand.Encoding is not OperandEncoding.MASK);
    }

    private static InstructionOperand? GetMemoryOperand(InstructionDefinition row)
    {
        return GetVisibleOperands(row).FirstOrDefault(IsMemoryOperand);
    }

    // The filter operand_size compares its value with the first line of the map table, as
    // ZydisNodeHandlerOperandSize in zydis does.
    private static bool Admits(InstructionDefinition definition, PrefixState state, int defaultOperandSize)
    {
        return Admits(definition, ModeNode.NodeDefinition.Instance, $"{state.Mode}") &&
               Admits(definition, OperandSizeNode.NodeDefinition.Instance, $"{defaultOperandSize}") &&
               Admits(definition, RexWNode.NodeDefinition.Instance, state.HasRexW ? "1" : "0");
    }

    private static bool Admits(InstructionDefinition definition, DecisionNodeDefinition filter, string slot)
    {
        return definition.GetDecisionNodeIndex(filter) is not { } index ||
               ((index.Index == filter.ParseSlotIndex(slot).Index) != index.IsNegated);
    }

    private static string GetClass(InstructionOperand operand, int operandSize)
    {
        return operand.Type switch
        {
            OperandType.ImplicitReg when operand.Register.GetRegisterClass() is RegisterClass.GPROSZ =>
                $"GPR{operandSize}",
            OperandType.ImplicitReg => operand.Register.GetRegisterClass().ToString(),
            OperandType.GPR16_32_64 => $"GPR{operandSize}",
            OperandType.GPR32_32_64 => $"GPR{Math.Max(operandSize, 32)}",
            OperandType.GPR16_32_32 => $"GPR{Math.Min(operandSize, 32)}",
            OperandType.FPR => nameof(RegisterClass.X87),
            OperandType.SREG => nameof(RegisterClass.SEGMENT),
            OperandType.BND => nameof(RegisterClass.BOUND),
            OperandType.CR => nameof(RegisterClass.CONTROL),
            OperandType.DR => nameof(RegisterClass.DEBUG),
            OperandType.MEM or OperandType.MOFFS or OperandType.ImplicitMem => nameof(OperandType.MEM),
            OperandType.ImplicitImm1 => nameof(OperandType.IMM),
            _ => operand.Type.ToString()
        };
    }

    private static bool IsMemoryOperand(InstructionOperand operand)
    {
        return operand.Type is OperandType.MEM or OperandType.MOFFS or OperandType.ImplicitMem or
            OperandType.MEMVSIBX or OperandType.MEMVSIBY or OperandType.MEMVSIBZ;
    }

    private static int GetWidth(InstructionOperand operand, int operandSize)
    {
        return operandSize switch
        {
            16 => operand.Width16,
            32 => operand.Width32,
            _ => operand.Width64
        };
    }

    private static int GetVectorLength(InstructionDefinition definition)
    {
        if (definition.GetDecisionNodeIndex(VectorLengthNode.NodeDefinition.Instance) is { } index)
        {
            return 128 << index.Index;
        }

        return definition.Evex!.VectorLength switch
        {
            VectorLength.V128 => 128,
            VectorLength.V256 => 256,
            VectorLength.V512 => 512,
            var value => throw new ArgumentOutOfRangeException(nameof(definition), value, null)
        };
    }

    private static int GetElementSize(EvexElementSize elementSize)
    {
        return elementSize switch
        {
            EvexElementSize.E16 => 16,
            EvexElementSize.E32 => 32,
            EvexElementSize.E64 => 64,
            _ => throw new ArgumentOutOfRangeException(nameof(elementSize), elementSize, null)
        };
    }

    /// <summary>
    /// A row at one of the eight prefix states that one of its definitions admits. <see cref="Operands"/> holds the
    /// classes of its visible operands, and the broadcast factor for an instance under a broadcast.
    /// </summary>
    private readonly record struct Instance(
        InstructionDefinition Row, HashSet<DecisionNodeIndex?> OperandSizeFilters, PrefixState State, int OperandSize,
        int DefaultOperandSize, string Operands, int? MemorySize);

    /// <summary>
    /// An instance in a syntax, at one address size where the name of the row follows it, with the text of the name.
    /// </summary>
    private readonly record struct SyntaxInstance(Instance Instance, int? AddressSize, string Text);

    /// <summary>
    /// The machine mode and the prefixes of a column of <see cref="OperandSizeMaps"/>.
    /// </summary>
    private readonly record struct PrefixState(int Mode, bool Has66, bool HasRexW);
}
