using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

using Zydis.Generator.Core.Helpers;
using Zydis.Generator.Enums;

namespace Zydis.Generator.Core.Definitions.Builder;

/// <summary>
/// Maintains a collection of instruction definitions per encoding while ensuring a deterministic order.
/// Deduplicates definitions during insertion.
/// </summary>
internal sealed class DefinitionRegistry : IEnumerable<InstructionDefinition>
{
    private static readonly SortedDictionary<InstructionDefinition, List<InstructionDefinition>> Empty = new(InstructionDefinitionTableComparer.Instance);

    private readonly SortedSet<InstructionDefinition> _instructions = new(InstructionDefinitionTableComparer.Instance);
    private readonly Dictionary<InstructionEncoding, SortedDictionary<InstructionDefinition, List<InstructionDefinition>>> _encodingInstructions = [];

    public IEnumerable<InstructionDefinition> this[InstructionEncoding encoding] => _encodingInstructions.GetValueOrDefault(encoding, Empty).Keys;

    /// <summary>
    /// Retrieves the unique identifier for the specified instruction definition.
    /// </summary>
    /// <param name="definition">The instruction definition for which to retrieve the identifier.</param>
    /// <returns>The unique identifier associated with the specified instruction definition.</returns>
    /// <exception cref="ArgumentException">Thrown if the instruction encoding or definition is unknown.</exception>
    public int GetDefinitionId(InstructionDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        if (!_encodingInstructions.TryGetValue(definition.Encoding, out var instructions))
        {
            throw new ArgumentException("Unknown instruction encoding.", nameof(definition));
        }

        if (!instructions.ContainsKey(definition))
        {
            throw new ArgumentException("Unknown instruction definition.", nameof(definition));
        }

        return instructions.Index().First(x => InstructionDefinitionTableComparer.Instance.Compare(x.Item.Key, definition) is 0).Index;
    }

    /// <summary>
    /// Returns each row of the table of <paramref name="encoding"/> with the definitions that it stands for, in the
    /// order of their insertion.
    /// </summary>
    public IEnumerable<(InstructionDefinition Row, IReadOnlyList<InstructionDefinition> Definitions)> GetRows(
        InstructionEncoding encoding)
    {
        return _encodingInstructions.GetValueOrDefault(encoding, Empty)
            .Select(pair => (pair.Key, (IReadOnlyList<InstructionDefinition>)pair.Value));
    }

    /// <summary>
    /// Inserts a new instruction definition into the registry.
    /// </summary>
    /// <param name="definition">The instruction definition to insert.</param>
    /// <remarks>
    /// If the encoding of the provided definition does not exist in the collection, a new entry is created. The definition is then added
    /// to a sorted dictionary associated with its encoding.
    /// </remarks>
    public void InsertDefinition(InstructionDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        if (!_encodingInstructions.TryGetValue(definition.Encoding, out var instructions))
        {
            instructions = new SortedDictionary<InstructionDefinition, List<InstructionDefinition>>(InstructionDefinitionTableComparer.Instance);
            _encodingInstructions.Add(definition.Encoding, instructions);
        }

        if (instructions.TryGetValue(definition, out var mergedDefinitions))
        {
            mergedDefinitions.Add(definition);
            return;
        }

        _instructions.Add(definition);
        instructions.Add(definition, [definition]);
    }

    public IEnumerator<InstructionDefinition> GetEnumerator()
    {
        return _instructions.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }
}

/// <summary>
/// Provides a mechanism to compare <see cref="InstructionDefinition"/> objects, ignoring all properties that are irrelevant for building
/// the instruction definition tables (e.g. all pattern related properties).
/// </summary>
internal sealed class InstructionDefinitionTableComparer :
    IComparer<InstructionDefinition>
{
    public static readonly InstructionDefinitionTableComparer Instance = new();

    public int Compare(InstructionDefinition? x, InstructionDefinition? y)
    {
        return FluentComparer.Compare(x, y,
            x => x.Compare(x => x.Mnemonic),
            x => x.Compare(x => x.MetaInfo),
            x => x.Compare(x => x.AffectedFlags),
            x => x.Compare(x => x.Vex),
            x => x.Compare(x => x.Evex),
            x => x.Compare(x => x.Mvex),
            x => x.Compare(x => x.OpsizeMap),
            x => x.Compare(x => x.AdsizeMap),
            x => x.CompareSequence(x => x.Operands),
            x => x.Compare(x => x.PrefixFlags),
            x => x.Compare(x => x.ExceptionClass),
            x => x.Compare(x => x.Flags),
            x => x.Compare(x => x.Cpl),
            x => x.Compare(GetSyntaxKey, string.CompareOrdinal)
        );
    }

    // The key lists the entries of each map of the annotation in the order of their syntaxes, so two definitions
    // compare equal on it exactly where their annotations hold the same entries.
    private static string? GetSyntaxKey(InstructionDefinition definition)
    {
        if (definition.GetAnnotation<AnnotationSyntax>() is not { } annotation)
        {
            return null;
        }

        return string.Join(';',
            GetEntries(annotation.Names, name => name),
            GetEntries(annotation.Keywords, keywords => string.Join(',', keywords)),
            GetEntries(annotation.OperandOrder, order => $"{order}"));
    }

    private static string GetEntries<TValue>(IReadOnlyDictionary<Syntax, TValue>? map, Func<TValue, string> format)
    {
        return string.Join(' ', (map ?? new Dictionary<Syntax, TValue>())
            .OrderBy(entry => entry.Key)
            .Select(entry => $"{entry.Key}={format(entry.Value)}"));
    }
}
