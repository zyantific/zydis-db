using System.Collections.Generic;

using Zydis.Generator.Core.Definitions;
using Zydis.Generator.Enums;

namespace Zydis.Generator.Core.Tests;

/// <summary>
/// The rows of <c>datafiles/syntaxes.json</c>, built in code so that a test does not depend on the datafile.
/// </summary>
internal static class TestSyntaxes
{
    private static readonly SyntaxPrefixKeywords Keywords = new()
    {
        Osz16 = "data16",
        Osz32 = "data32",
        RexW = "rex64"
    };

    public static readonly SyntaxDefinition Intel = new()
    {
        Syntax = Syntax.Intel,
        TypecastSizes = [8, 16, 32, 48, 64, 80, 128, 256, 512],
        SizeLetters = new Dictionary<string, IReadOnlyDictionary<int, string>>
        {
            ["general"] = new Dictionary<int, string> { [64] = "q" }
        },
        PrefixKeywords = Keywords
    };

    public static readonly SyntaxDefinition Att = new()
    {
        Syntax = Syntax.Att,
        OperandOrder = SyntaxOperandOrder.Reversed,
        DeriveSizeLetters = true,
        SizeLetters = new Dictionary<string, IReadOnlyDictionary<int, string>>
        {
            ["abs"] = new Dictionary<int, string> { [64] = "abs" },
            ["dword_source"] = new Dictionary<int, string> { [16] = "xd", [32] = "xd", [64] = "lq" },
            ["general"] = new Dictionary<int, string> { [8] = "b", [16] = "w", [32] = "l", [64] = "q" },
            ["vector"] = new Dictionary<int, string> { [128] = "x", [256] = "y", [512] = "z" },
            ["word_source"] = new Dictionary<int, string> { [16] = "xw", [32] = "wl", [64] = "wq" },
            ["x87_integer"] = new Dictionary<int, string> { [16] = "s", [32] = "l", [64] = "ll" },
            ["x87_real"] = new Dictionary<int, string> { [32] = "s", [64] = "l", [80] = "t" }
        },
        PrefixKeywords = Keywords
    };

    public static readonly SyntaxDefinition Masm = new()
    {
        Syntax = Syntax.Masm,
        Parent = Syntax.Intel,
        SizeLetters = new Dictionary<string, IReadOnlyDictionary<int, string>>
        {
            ["general"] = new Dictionary<int, string> { [16] = "w", [32] = "d" }
        }
    };

    public static readonly SyntaxDefinition[] All = [Intel, Att, Masm];
}
