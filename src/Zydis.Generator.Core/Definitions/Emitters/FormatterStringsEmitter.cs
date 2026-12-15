using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Zydis.Generator.Core.CodeGeneration;
using Zydis.Generator.Core.Definitions.Builder;
using Zydis.Generator.Enums;

namespace Zydis.Generator.Core.Definitions.Emitters;

internal static class FormatterStringsEmitter
{
    public static async Task EmitAsync(StreamWriter writer, FormatterStringsRegistry registry)
    {
        await writer.WriteLineAsync("#pragma pack(push, 1)\n").ConfigureAwait(false);

        var declarationWriter = DeclarationWriter.Create(writer, false);
        foreach (var definition in registry.Definitions)
        {
            await EmitDefinitionAsync(writer, declarationWriter, definition).ConfigureAwait(false);

            var upperCaseVariant = CreateUpperCaseVariant(definition);
            if (upperCaseVariant != null)
            {
                await EmitDefinitionAsync(writer, declarationWriter, upperCaseVariant).ConfigureAwait(false);
            }
        }

        await writer.WriteLineAsync("#pragma pack(pop)").ConfigureAwait(false);
    }

    private static async Task EmitDefinitionAsync(StreamWriter writer, DeclarationWriter declarationWriter,
        FormatterStringDefinition definition)
    {
        var cName = definition.Name.ToUpperInvariant();
        var fullString = definition.FullString;
        Debug.Assert(fullString != null, "definition.FullString != null");
        declarationWriter
            .WriteZydisShortStringDefinition(cName, fullString)
            .WriteNewline();

        var tokens = definition.Tokens;
        if (tokens != null && tokens.Length > 0)
        {
            // size per token:
            //  - 1 byte for type
            //  - 1 byte for length of the token
            //  - n bytes for token string contents
            //  - 1 byte for zero-termination
            var size = (tokens.Length * 3) + fullString.Length;
            var initializerListWriter = declarationWriter.BeginDeclaration("static const", $@"struct ZydisPredefinedToken{cName}_
{{
  ZyanU8 size;
  ZyanU8 next;
  ZyanU8 data[{size}];
}}", $"TOK_DATA_{cName}")
                .WriteInitializerList(false)
                .BeginList()
                .WriteInteger(size) // size
                .WriteInteger(size - tokens.Last().Value.Length - 1); // next (offset to the string of the last token)
            var tokenListWriter = initializerListWriter
                .WriteInitializerList()
                .BeginList();
            var i = 0;
            foreach (var token in tokens)
            {
                tokenListWriter
                    .WriteExpression(token.Type.ToZydisString()) // ZydisFormatterToken.type
                    .WriteInteger(i + 1 == tokens.Length ? 0 : token.Value.Length + 1); // ZydisFormatterToken.next
                foreach (var ch in token.Value)
                {
                    tokenListWriter.WriteChar(ch);
                }
                tokenListWriter.WriteChar('\0');
                i++;
            }
            tokenListWriter.EndList();
            initializerListWriter.EndList();
            declarationWriter.EndDeclaration();
            await writer.WriteLineAsync().ConfigureAwait(false);
            if (!definition.SkipPointerDefinition)
            {
                declarationWriter.BeginDeclaration("static const", "ZydisPredefinedToken* const", $"TOK_{cName}")
                    .WriteInitializerExpression($"(const ZydisPredefinedToken* const)&TOK_DATA_{cName}")
                    .EndDeclaration();
                await writer.WriteLineAsync().ConfigureAwait(false);
            }
            await writer.WriteLineAsync().ConfigureAwait(false);
        }
    }

    private static FormatterStringDefinition? CreateUpperCaseVariant(FormatterStringDefinition definition)
    {
        // Each plain string with a letter extends the mnemonic token, so it converts as a whole.
        var variant = definition with
        {
            Name = definition.Name + "_upper",
            Tokens = definition.Tokens?
                .Select(token => HasLetterCaseProperty(token.Type) ? token with { Value = ToUpperAscii(token.Value) } : token)
                .ToArray(),
            StringLiteral = definition.StringLiteral is null ? null : ToUpperAscii(definition.StringLiteral)
        };

        return variant.FullString == definition.FullString ? null : variant;
    }

    // The token types that have a ZYDIS_FORMATTER_PROP_UPPERCASE_* property in zydis.
    private static bool HasLetterCaseProperty(TokenType type)
    {
        return type is TokenType.Decorator or TokenType.Mnemonic or TokenType.Prefix or TokenType.Register or
            TokenType.Typecast;
    }

    // The conversion of ZydisStringAppendShortCase and ZydisFormatterBufferAppendPredefinedCase in zydis, which
    // changes `a` to `z` alone.
    private static string ToUpperAscii(string value)
    {
        return string.Create(value.Length, value, static (span, source) =>
        {
            for (var i = 0; i < source.Length; ++i)
            {
                var ch = source[i];
                span[i] = ch is >= 'a' and <= 'z' ? (char)(ch - ('a' - 'A')) : ch;
            }
        });
    }
}
