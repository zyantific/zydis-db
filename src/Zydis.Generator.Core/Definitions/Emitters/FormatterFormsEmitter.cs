using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Zydis.Generator.Core.Definitions.Builder;
using Zydis.Generator.Enums;

namespace Zydis.Generator.Core.Definitions.Emitters;

internal static class FormatterFormsEmitter
{
    // The definition tables in the order of ZydisInstructionEncoding in zydis, which numbers the forms across the
    // tables, each with the macro that leaves it out of a build as in InstructionDefinitions.inc.
    private static readonly (InstructionEncoding Encoding, string Name, string? FeatureGuard)[] Tables =
    [
        (InstructionEncoding.Default, "LEGACY", null),
        (InstructionEncoding.AMD3DNOW, "3DNOW", null),
        (InstructionEncoding.XOP, "XOP", null),
        (InstructionEncoding.VEX, "VEX", null),
        (InstructionEncoding.EVEX, "EVEX", "ZYDIS_DISABLE_AVX512"),
        (InstructionEncoding.MVEX, "MVEX", "ZYDIS_DISABLE_KNC")
    ];

    public static async Task EmitFormNumbersAsync(StreamWriter writer, DefinitionRegistry definitionRegistry)
    {
        foreach (var (encoding, name, featureGuard) in Tables)
        {
            var count = definitionRegistry[encoding].Count();

            if (featureGuard is null)
            {
                await writer.WriteLineAsync($"#define ZYDIS_FORM_COUNT_{name} {count}").ConfigureAwait(false);
                continue;
            }

            await writer.WriteLineAsync($"#ifndef {featureGuard}").ConfigureAwait(false);
            await writer.WriteLineAsync($"#   define ZYDIS_FORM_COUNT_{name} {count}").ConfigureAwait(false);
            await writer.WriteLineAsync("#else").ConfigureAwait(false);
            await writer.WriteLineAsync($"#   define ZYDIS_FORM_COUNT_{name} 0").ConfigureAwait(false);
            await writer.WriteLineAsync("#endif").ConfigureAwait(false);
        }

        await writer.WriteLineAsync().ConfigureAwait(false);

        string? previous = null;
        foreach (var (_, name, _) in Tables)
        {
            await writer.WriteLineAsync(previous is null
                ? $"#define ZYDIS_FORM_BASE_{name} 0"
                : $"#define ZYDIS_FORM_BASE_{name} (ZYDIS_FORM_BASE_{previous} + ZYDIS_FORM_COUNT_{previous})")
                .ConfigureAwait(false);
            previous = name;
        }

        await writer.WriteLineAsync(
                $"#define ZYDIS_FORM_COUNT (ZYDIS_FORM_BASE_{previous} + ZYDIS_FORM_COUNT_{previous})")
            .ConfigureAwait(false);
    }

    public static async Task EmitFormTableAsync(StreamWriter writer, DefinitionRegistry definitionRegistry,
        FormatterFormRegistry formRegistry, IEnumerable<SyntaxDefinition> syntaxes)
    {
        var orderedSyntaxes = syntaxes.OrderBy(syntax => syntax.Syntax).ToList();

        await writer.WriteLineAsync("const ZydisFormatterForm FORMATTER_FORMS[] =").ConfigureAwait(false);
        await writer.WriteLineAsync("{").ConfigureAwait(false);

        foreach (var (encoding, _, featureGuard) in Tables)
        {
            if (featureGuard is not null)
            {
                await writer.WriteLineAsync($"#ifndef {featureGuard}").ConfigureAwait(false);
            }

            foreach (var row in definitionRegistry[encoding])
            {
                var arguments = orderedSyntaxes.SelectMany(syntax => GetArguments(formRegistry, syntax, row));
                await writer.WriteLineAsync(
                    $"    /* {row.Mnemonic} */ ZYDIS_FORMATTER_FORM({string.Join(", ", arguments)}),")
                    .ConfigureAwait(false);
            }

            if (featureGuard is not null)
            {
                await writer.WriteLineAsync("#endif").ConfigureAwait(false);
            }
        }

        await writer.WriteLineAsync("};").ConfigureAwait(false);
    }

    private static IEnumerable<string> GetArguments(FormatterFormRegistry formRegistry, SyntaxDefinition syntax,
        InstructionDefinition row)
    {
        yield return formRegistry.GetSizeDecision(syntax.Syntax, row) is SizeDecision.Needed
            ? "ZYDIS_FORM_SIZE_NEEDED"
            : "ZYDIS_FORM_SIZE_IMPLIED";

        if (syntax.PrefixKeywords is not null)
        {
            yield return formRegistry.HasOperandSizeFlag(syntax.Syntax, row) ? "ZYAN_TRUE" : "ZYAN_FALSE";
        }
    }
}
