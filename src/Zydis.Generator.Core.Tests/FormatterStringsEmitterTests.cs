using System.IO;
using System.Text;
using System.Threading.Tasks;

using Xunit;

using Zydis.Generator.Core.Definitions;
using Zydis.Generator.Core.Definitions.Builder;
using Zydis.Generator.Core.Definitions.Emitters;
using Zydis.Generator.Enums;

namespace Zydis.Generator.Core.Tests;

public class FormatterStringsEmitterTests
{
    [Fact]
    public async Task EmitAsync_TokenList_EmitsVariantWithCaseTokensInUpperCase()
    {
        var text = await EmitTextAsync(new FormatterStringDefinition
        {
            Name = "sample",
            Tokens =
            [
                new FormatterStringToken { Value = "ab", Type = TokenType.Delimiter },
                new FormatterStringToken { Value = "rz-sae", Type = TokenType.Decorator }
            ]
        });

        Assert.Contains("""ZYDIS_MAKE_SHORTSTRING(SAMPLE_UPPER, "abRZ-SAE");""", text);
        Assert.Contains(
            """} TOK_DATA_SAMPLE_UPPER = { 14, 7, { ZYDIS_TOKEN_DELIMITER, 3, 'a', 'b', '\0', ZYDIS_TOKEN_DECORATOR, 0, 'R', 'Z', '-', 'S', 'A', 'E', '\0' } };""",
            text);
        Assert.Contains(
            "static const ZydisPredefinedToken* const TOK_SAMPLE_UPPER = (const ZydisPredefinedToken* const)&TOK_DATA_SAMPLE_UPPER;",
            text);
    }

    [Fact]
    public async Task EmitAsync_PlainString_EmitsVariantInUpperCase()
    {
        var text = await EmitTextAsync(new FormatterStringDefinition { Name = "far", StringLiteral = " far" });

        Assert.Contains("""ZYDIS_MAKE_SHORTSTRING(FAR_UPPER, " FAR");""", text);
    }

    [Fact]
    public async Task EmitAsync_UpperCaseFormEqualsText_EmitsNoVariant()
    {
        var text = await EmitTextAsync(
            new FormatterStringDefinition
            {
                Name = "register",
                Tokens = [new FormatterStringToken { Value = "%", Type = TokenType.Register }]
            },
            new FormatterStringDefinition { Name = "whitespace", StringLiteral = " " });

        Assert.DoesNotContain("_UPPER", text);
    }

    [Fact]
    public async Task EmitAsync_PrefixKeywords_EmitsPrefixTokenWithSpace()
    {
        var registry = new FormatterStringsRegistry();
        registry.AddPrefixKeywords(
        [
            new SyntaxDefinition
            {
                Syntax = Syntax.Intel,
                TypecastSizes = [8, 16, 32, 48, 64, 80, 128, 256, 512],
                PrefixKeywords = new SyntaxPrefixKeywords { Osz16 = "data16", Osz32 = "data32", RexW = "rex64" }
            }
        ]);

        var text = await EmitTextAsync(registry);

        Assert.Contains("""ZYDIS_MAKE_SHORTSTRING(PREF_OSZ16_INTEL, "data16 ");""", text);
        Assert.Contains(
            """} TOK_DATA_PREF_OSZ16_INTEL = { 13, 11, { ZYDIS_TOKEN_PREFIX, 7, 'd', 'a', 't', 'a', '1', '6', '\0', ZYDIS_TOKEN_WHITESPACE, 0, ' ', '\0' } };""",
            text);
        Assert.Contains("""ZYDIS_MAKE_SHORTSTRING(PREF_OSZ16_INTEL_UPPER, "DATA16 ");""", text);
        Assert.Contains("""ZYDIS_MAKE_SHORTSTRING(PREF_OSZ32_INTEL, "data32 ");""", text);
        Assert.Contains("""ZYDIS_MAKE_SHORTSTRING(PREF_REX_W_INTEL, "rex64 ");""", text);
    }

    private static async Task<string> EmitTextAsync(params FormatterStringDefinition[] definitions)
    {
        var registry = new FormatterStringsRegistry();
        registry.Definitions.AddRange(definitions);

        return await EmitTextAsync(registry).ConfigureAwait(false);
    }

    private static async Task<string> EmitTextAsync(FormatterStringsRegistry registry)
    {
        using var stream = new MemoryStream();
        using var writer = new StreamWriter(stream);
        await FormatterStringsEmitter.EmitAsync(writer, registry).ConfigureAwait(false);
        await writer.FlushAsync().ConfigureAwait(false);

        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
