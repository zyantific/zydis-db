using System.IO;
using System.Text.RegularExpressions;

namespace Zydis.Generator.Core.Definitions.Builder;

/// <summary>
/// The size that the placeholder of a name template writes the letters of.
/// </summary>
internal enum SizeSource
{
    /// <summary>
    /// The effective address size.
    /// </summary>
    Asz,

    /// <summary>
    /// The size of the memory operand, or the effective operand size of a form without one.
    /// </summary>
    Mem,

    /// <summary>
    /// The effective operand size.
    /// </summary>
    Osz,

    /// <summary>
    /// The effective operand size where it differs from the default operand size.
    /// </summary>
    PrefixOsz
}

/// <summary>
/// The name of a form in a syntax: a name with at most one placeholder, which stands for the letters that a set of
/// size letters of <see cref="Origin"/> holds for a size.
/// </summary>
internal sealed partial record NameTemplate(
    string Text, string Prefix, SizeSource? Source, string? Set, string Suffix, SyntaxDefinition Origin)
{
    /// <summary>
    /// The name without the letters of the placeholder.
    /// </summary>
    public string Bare => Prefix + Suffix;

    public static NameTemplate Parse(string text, SyntaxDefinition origin, InstructionDefinition row)
    {
        var match = TemplatePattern().Match(text);
        SizeSource? source = match.Success && match.Groups["placeholder"].Success
            ? match.Groups["source"].Value switch
            {
                "" or "mem" => SizeSource.Mem,
                "asz" => SizeSource.Asz,
                "osz" => SizeSource.Osz,
                "prefix_osz" => SizeSource.PrefixOsz,
                _ => null
            }
            : null;
        var set = match.Groups["set"].Success ? match.Groups["set"].Value : null;

        if (!match.Success || (match.Groups["placeholder"].Success && source is null) ||
            (set is not null && !origin.SizeLetters.ContainsKey(set)))
        {
            throw new InvalidDataException(
                $"Definition '{row.Mnemonic}' (opcode 0x{row.Opcode:X2}) has the {origin.Syntax} name '{text}', " +
                "which is no name with at most one placeholder of a known source and a set of the syntax.");
        }

        return new NameTemplate(text, match.Groups["prefix"].Value, source, set, match.Groups["suffix"].Value, origin);
    }

    // A name without braces, apart from one placeholder of the form {sz}, {sz:<source>} or {sz:<source>:<set>}.
    [GeneratedRegex(@"^(?<prefix>[^{}]*)" +
        @"(?<placeholder>\{sz(:(?<source>[a-z_]+)(:(?<set>[a-z0-9_]+))?)?\})?" +
        @"(?<suffix>[^{}]*)$")]
    private static partial Regex TemplatePattern();
}
