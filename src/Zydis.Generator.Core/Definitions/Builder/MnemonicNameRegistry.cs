using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Zydis.Generator.Enums;

namespace Zydis.Generator.Core.Definitions.Builder;

/// <summary>
/// The names of one template of a mnemonic in a syntax, one per slot of the layout that the size source of its
/// placeholder selects, where a template without a placeholder has a null source and one slot.
/// </summary>
internal sealed record MnemonicRecord(string Mnemonic, SizeSource? Source, int FirstSlot,
    IReadOnlyList<string> Names);

/// <summary>
/// The entry of a mnemonic in the name table of a syntax: the one name of the mnemonic, or the index of its first
/// record.
/// </summary>
internal readonly record struct MnemonicEntry(string? Name, int Record);

/// <summary>
/// Numbers the name templates of each mnemonic and lays out the names of each syntax: one pool of names, the records
/// of the mnemonics whose name varies, and one table per syntax.
/// </summary>
internal sealed class MnemonicNameRegistry
{
    // The sizes of the slots of each layout, where null stands for the name without a letter. A template without a
    // placeholder has one slot.
    private static readonly int?[] OneSlot = [null];

    // The slots of the effective address size for the source asz, and of the effective operand size for osz and
    // prefix_osz. For prefix_osz the formatter takes the first slot at the default operand size.
    private static readonly int?[] OperandSizeSlots = [null, 16, 32, 64];

    // The slots of the size of the memory operand for the source mem, or of the effective operand size of a form
    // without one.
    private static readonly int?[] MemorySlots = [null, 8, 16, 32, 64, 80, 128, 256, 512];

    private readonly Dictionary<InstructionDefinition, int> _templateNumbers = new(ReferenceEqualityComparer.Instance);
    private readonly List<MnemonicRecord> _records = [];
    private readonly Dictionary<Syntax, IReadOnlyList<MnemonicEntry>> _tables = [];
    private readonly List<string> _pool = [];
    private int _slotCount;

    /// <summary>
    /// The members of the mnemonic enum, <c>invalid</c> first.
    /// </summary>
    public IReadOnlyList<string> Mnemonics { get; private set; } = [];

    /// <summary>
    /// Each distinct name once: the names of the mnemonic enum in its order, then each other name in ordinal order.
    /// </summary>
    public IReadOnlyList<string> Pool => _pool;

    public IReadOnlyList<MnemonicRecord> Records => _records;

    /// <summary>
    /// The entries of each syntax, one per member of the mnemonic enum, in the order of the enum.
    /// </summary>
    public IReadOnlyDictionary<Syntax, IReadOnlyList<MnemonicEntry>> Tables => _tables;

    /// <summary>
    /// The largest number of templates of one mnemonic.
    /// </summary>
    public int TemplateCount { get; private set; }

    /// <summary>
    /// The first syntax of the enum, in which the first template of each mnemonic has the mnemonic as its name.
    /// </summary>
    public Syntax CanonicalSyntax { get; private set; }

    public int GetTemplateNumber(InstructionDefinition row)
    {
        return _templateNumbers[row];
    }

    public void Initialize(DefinitionRegistry definitions, FormatterFormRegistry forms,
        IEnumerable<SyntaxDefinition> syntaxes)
    {
        var orderedSyntaxes = syntaxes.OrderBy(syntax => syntax.Syntax).ToList();
        CanonicalSyntax = orderedSyntaxes[0].Syntax;

        Mnemonics =
            [.. new SortedSet<string>(definitions.Select(definition => definition.Mnemonic)).Prepend("invalid")];

        var rowsByMnemonic = Enum.GetValues<InstructionEncoding>()
            .SelectMany(definitions.GetRows)
            .Select(row => row.Row)
            .ToLookup(row => row.Mnemonic, StringComparer.Ordinal);

        // The rows of each template of a mnemonic, by number: the templates whose name in the canonical syntax is the
        // mnemonic first.
        var rowsByTemplate =
            new Dictionary<string, IReadOnlyList<IReadOnlyList<InstructionDefinition>>>(StringComparer.Ordinal);
        foreach (var rows in rowsByMnemonic)
        {
            var mnemonic = rows.Key;
            var groups = rows
                .Select(row => (Row: row, Names: orderedSyntaxes
                    .Select(syntax => forms.GetTemplate(syntax.Syntax, row)?.Text ?? mnemonic).ToList()))
                .GroupBy(pair => string.Join('\0', pair.Names), StringComparer.Ordinal)
                .OrderBy(group => group.First().Names[0] != mnemonic)
                .ThenBy(group => group.Key, StringComparer.Ordinal)
                .ToList();

            if (groups[0].First().Names[0] != mnemonic)
            {
                throw new InvalidDataException(
                    $"Mnemonic '{mnemonic}' has no template whose name in the syntax {CanonicalSyntax} is the " +
                    "mnemonic, so the name functions of zydis would answer with another name.");
            }

            foreach (var (number, group) in groups.Index())
            {
                foreach (var (row, _) in group)
                {
                    _templateNumbers.Add(row, number);
                }
            }

            rowsByTemplate.Add(mnemonic, [.. groups.Select(group => group.Select(pair => pair.Row).ToList())]);
        }

        TemplateCount = rowsByTemplate.Values.Max(templateRows => templateRows.Count);

        var otherNames = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var syntax in orderedSyntaxes)
        {
            var table = new List<MnemonicEntry> { new("invalid", 0) };
            foreach (var mnemonic in Mnemonics.Skip(1))
            {
                // A syntax with a parent takes the entry of its parent for a mnemonic without a name of its own.
                if (syntax.Parent is { } parent &&
                    !rowsByMnemonic[mnemonic].Any(row => forms.GetTemplate(syntax.Syntax, row)?.Origin == syntax))
                {
                    // Each syntax sets its own keyword flags, which change the names of a template with a placeholder.
                    if (rowsByMnemonic[mnemonic].Any(row =>
                            !forms.GetNames(syntax.Syntax, row).SequenceEqual(forms.GetNames(parent, row))))
                    {
                        throw new InvalidDataException(
                            $"Mnemonic '{mnemonic}' has other names in the syntax {syntax.Syntax} than in its " +
                            $"parent {parent}, so the entry of the parent does not hold them.");
                    }

                    table.Add(_tables[parent][table.Count]);
                    continue;
                }

                var templateRows = rowsByTemplate[mnemonic];
                var templates = templateRows.Select(group => forms.GetTemplate(syntax.Syntax, group[0])).ToList();

                if (templates.Select(template => template?.Text ?? mnemonic).Distinct().Count() is 1 &&
                    templates[0]?.Source is null)
                {
                    var name = templates[0]?.Text ?? mnemonic;
                    otherNames.Add(name);
                    table.Add(new MnemonicEntry(name, 0));
                    continue;
                }

                table.Add(new MnemonicEntry(null, _records.Count));
                for (var number = 0; number < templates.Count; ++number)
                {
                    var record = CreateRecord(forms, syntax.Syntax, mnemonic, templates[number], templateRows[number]);
                    otherNames.UnionWith(record.Names);
                    _records.Add(record);
                }
            }

            _tables.Add(syntax.Syntax, table);
        }

        _pool.AddRange(Mnemonics);
        otherNames.ExceptWith(Mnemonics);
        _pool.AddRange(otherNames);
    }

    private MnemonicRecord CreateRecord(FormatterFormRegistry forms, Syntax syntax, string mnemonic,
        NameTemplate? template, IEnumerable<InstructionDefinition> rows)
    {
        var layout = template?.Source switch
        {
            SizeSource.Mem => MemorySlots,
            null => OneSlot,
            _ => OperandSizeSlots
        };

        // The first slot is the name without a letter, and so is each slot that no instance reaches.
        var bare = template?.Bare ?? mnemonic;
        var names = new string?[layout.Length];
        names[0] = bare;

        foreach (var (size, name) in rows.SelectMany(row => forms.GetNames(syntax, row)))
        {
            var slot = Math.Max(Array.IndexOf(layout, size), 0);
            if (names[slot] is { } other && other != name)
            {
                throw new InvalidDataException(
                    $"Mnemonic '{mnemonic}' needs the names '{other}' and '{name}' in one slot of its {syntax} " +
                    $"template '{template?.Text}'.");
            }

            names[slot] = name;
        }

        var record = new MnemonicRecord(mnemonic, template?.Source, _slotCount,
            [.. names.Select(name => name ?? bare)]);
        _slotCount += layout.Length;
        return record;
    }
}
