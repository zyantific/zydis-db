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
        FormatterFormRegistry formRegistry, MnemonicNameRegistry nameRegistry, IEnumerable<SyntaxDefinition> syntaxes)
    {
        var orderedSyntaxes = syntaxes.OrderBy(syntax => syntax.Syntax).ToList();

        await writer.WriteLineAsync($"#define ZYDIS_FORM_TEMPLATE_COUNT {nameRegistry.TemplateCount}")
            .ConfigureAwait(false);
        await writer.WriteLineAsync().ConfigureAwait(false);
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
                var arguments = orderedSyntaxes.SelectMany(syntax => GetArguments(formRegistry, syntax, row))
                    .Prepend(Flag(FormatterFormRegistry.HasDefaultOperandSize64(row)))
                    .Prepend($"{nameRegistry.GetTemplateNumber(row)}");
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

    // The arguments of each syntax row: the size decision of a row without a parent, the two keyword flags of a row
    // with prefix keywords, its own or those of its parent, and the order flag of a row with an operand order.
    private static IEnumerable<string> GetArguments(FormatterFormRegistry formRegistry, SyntaxDefinition syntax,
        InstructionDefinition row)
    {
        if (syntax.Parent is null)
        {
            yield return formRegistry.GetSizeDecision(syntax.Syntax, row) switch
            {
                SizeDecision.Needed => "ZYDIS_FORM_SIZE_NEEDED",
                SizeDecision.Defaulted => "ZYDIS_FORM_SIZE_DEFAULTED",
                _ => "ZYDIS_FORM_SIZE_IMPLIED"
            };
        }

        if (formRegistry.HasKeywords(syntax.Syntax))
        {
            yield return Flag(formRegistry.HasOperandSizeFlag(syntax.Syntax, row));
            yield return Flag(formRegistry.HasRexWFlag(syntax.Syntax, row));
        }

        if (syntax.OperandOrder is not null)
        {
            yield return Flag(row.GetAnnotation<AnnotationSyntax>()?.OperandOrder?.ContainsKey(syntax.Syntax) is true);
        }
    }

    private static string Flag(bool value)
    {
        return value ? "ZYAN_TRUE" : "ZYAN_FALSE";
    }
}
