using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Zydis.Generator.Core.DecoderTree;
using Zydis.Generator.Enums;

namespace Zydis.Generator.Core.Definitions.Builder;

/// <summary>
/// Whether a syntax writes the size of the memory operand of a row.
/// </summary>
internal enum SizeDecision
{
    /// <summary>
    /// The text of the row fixes the size of its memory operand, or the row has none.
    /// </summary>
    Implied,

    /// <summary>
    /// A form of the same machine mode prints the same text with a memory operand of another size.
    /// </summary>
    Needed
}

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

    private static readonly int[] Modes = [16, 16, 32, 32, 64, 64, 64, 64];

    // InstructionDefinitionTableComparer leaves out the encoding, since the registry keeps one set of rows per table,
    // and the sets of this class hold the rows of all tables.
    private static readonly Comparer<InstructionDefinition> RowComparer = Comparer<InstructionDefinition>.Create(
        (x, y) => x.Encoding != y.Encoding
            ? x.Encoding.CompareTo(y.Encoding)
            : InstructionDefinitionTableComparer.Instance.Compare(x, y));

    private readonly Dictionary<Syntax, SortedSet<InstructionDefinition>> _neededRows = [];
    private readonly Dictionary<Syntax, SortedSet<InstructionDefinition>> _flaggedRows = [];

    public void Initialize(DefinitionRegistry definitions, IEnumerable<SyntaxDefinition> syntaxes)
    {
        var instances = Enum.GetValues<InstructionEncoding>()
            .SelectMany(encoding => definitions[encoding])
            .SelectMany(row => CreateInstances(row, definitions.GetMergedDefinitions(row)))
            .ToList();

        var ambiguousTexts = instances
            .Where(instance => instance.MemorySize is not null)
            .GroupBy(instance => instance.Text)
            .Where(group => group.Select(instance => instance.MemorySize).Distinct().Count() > 1)
            .Select(group => group.Key)
            .ToHashSet();

        var neededRows = new SortedSet<InstructionDefinition>(
            instances
                .Where(instance => instance.MemorySize is not null && ambiguousTexts.Contains(instance.Text))
                .Select(instance => instance.Row),
            RowComparer);

        foreach (var syntax in syntaxes)
        {
            _neededRows.Add(syntax.Syntax, neededRows);

            if (syntax.PrefixKeywords is not null)
            {
                _flaggedRows.Add(syntax.Syntax,
                    GetFlaggedRows(definitions, instances, neededRows, syntax.TypecastSizes));
            }
        }
    }

    public SizeDecision GetSizeDecision(Syntax syntax, InstructionDefinition row)
    {
        return _neededRows[syntax].Contains(row) ? SizeDecision.Needed : SizeDecision.Implied;
    }

    /// <summary>
    /// Whether a 66H prefix changes what the row does in a machine mode while the text of the syntax stays the same.
    /// </summary>
    public bool HasOperandSizeFlag(Syntax syntax, InstructionDefinition row)
    {
        return _flaggedRows[syntax].Contains(row);
    }

    private static SortedSet<InstructionDefinition> GetFlaggedRows(DefinitionRegistry definitions,
        List<Instance> instances, SortedSet<InstructionDefinition> neededRows, IReadOnlyList<int> typecastSizes)
    {
        // The text of the syntax holds the size of the memory operand where the syntax writes it.
        string GetSyntaxText(Instance instance)
        {
            return instance.MemorySize is { } size && typecastSizes.Contains(size) && neededRows.Contains(instance.Row)
                ? $"{instance.Text} {size}"
                : instance.Text;
        }

        // The states 0, 2 and 4 carry no prefix, and 1, 3 and 5 carry 66H without REX.W in the same machine modes.
        var withoutPrefix = instances
            .Where(instance => instance.State is 0 or 2 or 4)
            .ToLookup(GetSyntaxText);

        var flaggedRows = new SortedSet<InstructionDefinition>(RowComparer);
        foreach (var instance in instances.Where(instance => instance.State is 1 or 3 or 5))
        {
            var changesSilently = withoutPrefix[GetSyntaxText(instance)].Any(other =>
                other.OperandSize != instance.OperandSize &&
                (ReferenceEquals(other.Row, instance.Row)
                    ? HasOperandThatFollows(instance.Row, other.OperandSize, instance.OperandSize)
                    : AreSplitByOperandSize(definitions, instance.Row, other.Row)));

            if (changesSilently)
            {
                flaggedRows.Add(instance.Row);
            }
        }

        return flaggedRows;
    }

    // Hidden operands count, since they carry what a 66H prefix changes on the stack and in the registers.
    private static bool HasOperandThatFollows(InstructionDefinition row, int operandSize, int otherOperandSize)
    {
        return (row.Operands ?? []).Any(operand =>
            GetWidth(operand, operandSize) != GetWidth(operand, otherOperandSize) ||
            GetClass(operand, operandSize) != GetClass(operand, otherOperandSize));
    }

    private static bool AreSplitByOperandSize(DefinitionRegistry definitions, InstructionDefinition row,
        InstructionDefinition otherRow)
    {
        var values = GetOperandSizeFilters(definitions, row);
        var otherValues = GetOperandSizeFilters(definitions, otherRow);

        return !values.Contains(null) && !otherValues.Contains(null) && !values.SetEquals(otherValues);
    }

    private static HashSet<DecisionNodeIndex?> GetOperandSizeFilters(DefinitionRegistry definitions,
        InstructionDefinition row)
    {
        return [.. definitions.GetMergedDefinitions(row)
            .Select(definition => definition.GetDecisionNodeIndex(OperandSizeNode.NodeDefinition.Instance))];
    }

    private static IEnumerable<Instance> CreateInstances(InstructionDefinition row,
        IReadOnlyList<InstructionDefinition> definitions)
    {
        // The formatter prints the write mask as a decorator, and leaves k0 out.
        var visibleOperands = (row.Operands ?? [])
            .Where(operand => operand.Visibility is not OperandVisibility.Hidden &&
                              operand.Encoding is not OperandEncoding.MASK)
            .ToList();

        var memoryOperands = visibleOperands.Where(IsMemoryOperand).ToList();
        if (memoryOperands.Count > 1)
        {
            throw new InvalidDataException(
                $"Definition '{row.Mnemonic}' (opcode 0x{row.Opcode:X2}) has two visible memory operands, but the " +
                "form table holds one size decision per row.");
        }

        var memoryOperand = memoryOperands.FirstOrDefault();
        var hasInstance = false;

        foreach (var definition in definitions)
        {
            for (var state = 0; state < Modes.Length; ++state)
            {
                if (!Admits(definition, state))
                {
                    continue;
                }

                hasInstance = true;
                var operandSize = OperandSizeMaps[(int)row.OpsizeMap][state];
                var table = row.Encoding is InstructionEncoding.MVEX ? "mvex" : "x86";
                var text = $"{table} {Modes[state]} {row.Mnemonic}" +
                           string.Concat(visibleOperands.Select(operand => " " + GetClass(operand, operandSize)));

                if (memoryOperand is null)
                {
                    yield return new Instance(row, state, operandSize, text, null);
                    continue;
                }

                var width = GetWidth(memoryOperand, operandSize);
                if (width is not 0)
                {
                    yield return new Instance(row, state, operandSize, text, width * 8);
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

                    yield return new Instance(row, state, operandSize, text, size);

                    if (evex.Functionality is EvexFunctionality.BC)
                    {
                        var elementSize = GetElementSize(evex.ElementSize);
                        yield return new Instance(row, state, operandSize, $"{text} 1to{size / elementSize}",
                            elementSize);
                    }

                    continue;
                }

                // A decorator names the conversion of an MVEX memory operand, and a tile operand has no size, so each
                // counts as one size, which differs from each size in bits.
                if (row.Encoding is InstructionEncoding.MVEX || row.MetaInfo.Category is "AMX_TILE")
                {
                    yield return new Instance(row, state, operandSize, text, 0);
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

    // The filter operand_size compares its value with the first line of the map table, as
    // ZydisNodeHandlerOperandSize in zydis does.
    private static bool Admits(InstructionDefinition definition, int state)
    {
        return Admits(definition, ModeNode.NodeDefinition.Instance, GetSlot(Modes[state])) &&
               Admits(definition, OperandSizeNode.NodeDefinition.Instance, GetSlot(OperandSizeMaps[0][state])) &&
               Admits(definition, RexWNode.NodeDefinition.Instance, state >= 6 ? 1 : 0);
    }

    private static bool Admits(InstructionDefinition definition, DecisionNodeDefinition filter, int slot)
    {
        return definition.GetDecisionNodeIndex(filter) is not { } index || ((index.Index == slot) != index.IsNegated);
    }

    private static int GetSlot(int size)
    {
        return size switch
        {
            16 => 0,
            32 => 1,
            64 => 2,
            _ => throw new ArgumentOutOfRangeException(nameof(size), size, null)
        };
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
    /// A row at one of the eight prefix states that one of its definitions admits.
    /// </summary>
    private readonly record struct Instance(
        InstructionDefinition Row, int State, int OperandSize, string Text, int? MemorySize);
}
