using System.Collections.Generic;
using System.Text.Json.Serialization;

using Zydis.Generator.Enums;

namespace Zydis.Generator.Core.Definitions;

/// <summary>
/// One row of <c>syntaxes.json</c>: the data that differs between the formatter syntaxes.
/// </summary>
public sealed record SyntaxDefinition
{
    [JsonPropertyName("syntax")]
    public required Syntax Syntax { get; init; }

    /// <summary>
    /// The sizes in bits that the syntax can write on a memory operand. The list follows the sizes for which the
    /// typecast printer of the syntax in zydis has a word, <c>ZydisFormatterIntelPrintTypecast</c> in
    /// <c>src/FormatterIntel.c</c> for Intel syntax.
    /// </summary>
    [JsonPropertyName("typecast_sizes")]
    public required IReadOnlyList<int> TypecastSizes { get; init; }

    [JsonPropertyName("prefix_keywords")]
    public SyntaxPrefixKeywords? PrefixKeywords { get; init; }
}

/// <summary>
/// The keywords that a syntax prints for a 66H prefix that selects the operand size and for a REX.W prefix.
/// </summary>
public sealed record SyntaxPrefixKeywords
{
    /// <summary>
    /// The keyword for a 66H prefix that selects 16 bits.
    /// </summary>
    [JsonPropertyName("osz16")]
    public required string Osz16 { get; init; }

    /// <summary>
    /// The keyword for a 66H prefix that selects 32 bits in 16-bit code.
    /// </summary>
    [JsonPropertyName("osz32")]
    public required string Osz32 { get; init; }

    /// <summary>
    /// The keyword for a REX.W prefix.
    /// </summary>
    [JsonPropertyName("rex_w")]
    public required string RexW { get; init; }
}
