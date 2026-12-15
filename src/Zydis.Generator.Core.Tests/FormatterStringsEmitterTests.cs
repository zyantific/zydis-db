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

    private static async Task<string> EmitTextAsync(params FormatterStringDefinition[] definitions)
    {
        var registry = new FormatterStringsRegistry();
        registry.Definitions.AddRange(definitions);

        using var stream = new MemoryStream();
        using var writer = new StreamWriter(stream);
        await FormatterStringsEmitter.EmitAsync(writer, registry).ConfigureAwait(false);
        await writer.FlushAsync().ConfigureAwait(false);

        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
