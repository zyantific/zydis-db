using System.Collections.Generic;
using System.Text.Json.Serialization;

using Zydis.Generator.Core.Serialization;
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
    /// The syntax whose typecast sizes, prefix keywords and name templates this syntax reads where it has none of its
    /// own. A syntax with a parent takes the size decisions of its parent.
    /// </summary>
    [JsonPropertyName("parent")]
    public Syntax? Parent { get; init; }

    /// <summary>
    /// The sizes in bits that the syntax can write on a memory operand. The list follows the sizes for which the
    /// typecast printer of the syntax in zydis has a word, <c>ZydisFormatterIntelPrintTypecast</c> in
    /// <c>src/FormatterIntel.c</c> for Intel syntax. A syntax without the list writes no size in front of a memory
    /// operand.
    /// </summary>
    [JsonPropertyName("typecast_sizes")]
    public IReadOnlyList<int>? TypecastSizes { get; init; }

    /// <summary>
    /// Whether the syntax writes the size of a memory operand as letters at the end of the name, where the generator
    /// derives the template of the name.
    /// </summary>
    [JsonPropertyName("derive_size_letters")]
    public bool DeriveSizeLetters { get; init; }

    /// <summary>
    /// The sets of size letters by name, each a map from a size in bits to the letters that a placeholder of a name
    /// template writes for it.
    /// </summary>
    [JsonPropertyName("size_letters")]
    public required IReadOnlyDictionary<string, IReadOnlyDictionary<int, string>> SizeLetters { get; init; }

    /// <summary>
    /// The order in which the syntax prints the operands, where a form can print them in another order.
    /// </summary>
    [JsonPropertyName("operand_order")]
    public SyntaxOperandOrder? OperandOrder { get; init; }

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

/// <summary>
/// The order in which a syntax prints the operands of an instruction.
/// </summary>
[JsonConverter(typeof(SnakeCaseStringEnumConverter<SyntaxOperandOrder>))]
public enum SyntaxOperandOrder
{
    /// <summary>
    /// From the last operand to the first.
    /// </summary>
    Reversed
}
