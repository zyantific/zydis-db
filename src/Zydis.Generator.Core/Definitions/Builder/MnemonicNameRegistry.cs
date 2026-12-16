using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Zydis.Generator.Enums;

namespace Zydis.Generator.Core.Definitions.Builder;

/// <summary>
/// How the formatter picks the name of a form from the slots of a record.
/// </summary>
internal enum MnemonicSelector
{
    /// <summary>
    /// The slot of the effective address size: no letter, then 16, 32 and 64 bits.
    /// </summary>
    Asz,

    /// <summary>
    /// The slot of the size of the memory operand, or of the effective operand size of a form without one: no
    /// letter, then 8, 16, 32, 64, 80, 128, 256 and 512 bits.
    /// </summary>
    Memory,

    /// <summary>
    /// The one slot.
    /// </summary>
    One,

    /// <summary>
    /// The slot of the effective operand size: no letter, then 16, 32 and 64 bits.
    /// </summary>
    Osz,

    /// <summary>
    /// The first slot at the default operand size, and the slot of the effective operand size else.
    /// </summary>
    OszPrefix
}

/// <summary>
/// The names of one template of a mnemonic in a syntax, one per slot of its selector.
/// </summary>
internal sealed record MnemonicRecord(string Mnemonic, MnemonicSelector Selector, int FirstSlot,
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
    // The sizes of the slots of each selector, where null stands for the name without a letter.
    private static readonly int?[] OneSlot = [null];
    private static readonly int?[] OperandSizeSlots = [null, 16, 32, 64];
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

    public int GetTemplateNumber(InstructionDefinition row)
    {
        return _templateNumbers[row];
    }

    public void Initialize(DefinitionRegistry definitions, FormatterFormRegistry forms,
        IEnumerable<SyntaxDefinition> syntaxes)
    {
        var orderedSyntaxes = syntaxes.OrderBy(syntax => syntax.Syntax).ToList();
        var canonicalSyntax = orderedSyntaxes[0].Syntax;

        Mnemonics =
            [.. new SortedSet<string>(definitions.Select(definition => definition.Mnemonic)).Prepend("invalid")];

        var rowsByMnemonic = Enum.GetValues<InstructionEncoding>()
            .SelectMany(definitions.GetRows)
            .Select(row => row.Row)
            .ToLookup(row => row.Mnemonic, StringComparer.Ordinal);

        // The templates of a mnemonic, by number: those whose name in the canonical syntax is the mnemonic first.
        var templatesByMnemonic = new Dictionary<string, List<IReadOnlyList<string>>>(StringComparer.Ordinal);
        foreach (var rows in rowsByMnemonic)
        {
            var mnemonic = rows.Key;
            var lists = rows
                .Select(row => (IReadOnlyList<string>)[.. orderedSyntaxes
                    .Select(syntax => forms.GetTemplate(syntax.Syntax, row)?.Text ?? mnemonic)])
                .DistinctBy(list => string.Join('\0', list))
                .OrderBy(list => list[0] != mnemonic)
                .ThenBy(list => list, Comparer<IReadOnlyList<string>>.Create(CompareOrdinal))
                .ToList();

            if (lists[0][0] != mnemonic)
            {
                throw new InvalidDataException(
                    $"Mnemonic '{mnemonic}' has no template whose name in the syntax {canonicalSyntax} is the " +
                    "mnemonic, so the name functions of zydis would answer with another name.");
            }

            foreach (var row in rows)
            {
                var list = orderedSyntaxes.Select(syntax => forms.GetTemplate(syntax.Syntax, row)?.Text ?? mnemonic);
                _templateNumbers.Add(row, lists.FindIndex(other => other.SequenceEqual(list)));
            }

            templatesByMnemonic.Add(mnemonic, lists);
        }

        TemplateCount = templatesByMnemonic.Values.Max(lists => lists.Count);

        var otherNames = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var syntax in orderedSyntaxes)
        {
            var table = new List<MnemonicEntry> { new("invalid", 0) };
            foreach (var mnemonic in Mnemonics.Skip(1))
            {
                var rows = rowsByMnemonic[mnemonic].ToList();

                // A syntax with a parent takes the entry of its parent for a mnemonic without a name of its own.
                if (syntax.Parent is { } parent &&
                    !rows.Any(row => forms.GetTemplate(syntax.Syntax, row)?.Origin == syntax))
                {
                    table.Add(_tables[parent][table.Count]);
                    continue;
                }

                var templates = Enumerable.Range(0, templatesByMnemonic[mnemonic].Count)
                    .Select(number => forms.GetTemplate(syntax.Syntax,
                        rows.First(row => _templateNumbers[row] == number)))
                    .ToList();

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
                    var record = CreateRecord(forms, syntax.Syntax, mnemonic, templates[number],
                        rows.Where(row => _templateNumbers[row] == number));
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
        var (selector, layout) = template?.Source switch
        {
            SizeSource.Asz => (MnemonicSelector.Asz, OperandSizeSlots),
            SizeSource.Mem => (MnemonicSelector.Memory, MemorySlots),
            SizeSource.Osz => (MnemonicSelector.Osz, OperandSizeSlots),
            SizeSource.PrefixOsz => (MnemonicSelector.OszPrefix, OperandSizeSlots),
            _ => (MnemonicSelector.One, OneSlot)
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

        var record = new MnemonicRecord(mnemonic, selector, _slotCount, [.. names.Select(name => name ?? bare)]);
        _slotCount += layout.Length;
        return record;
    }

    private static int CompareOrdinal(IReadOnlyList<string> x, IReadOnlyList<string> y)
    {
        return x.Zip(y).Select(pair => string.CompareOrdinal(pair.First, pair.Second))
            .FirstOrDefault(result => result is not 0);
    }
}
