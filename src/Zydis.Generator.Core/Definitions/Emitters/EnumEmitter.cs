using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Zydis.Generator.Core.CodeGeneration;

namespace Zydis.Generator.Core.Definitions.Emitters;

internal class EnumEmitter(string enumName, string prefix, IEnumerable<string> items)
{
    public async Task EmitDefinitionAsync(StreamWriter writer)
    {
        await WriterExtensions.WriteMultilineAsync(writer, $@"/**
 * Defines the `Zydis{enumName}` enum.
 */
typedef enum Zydis{enumName}_
{{").ConfigureAwait(false);
        foreach (var item in items)
        {
            await writer.WriteLineAsync($"    ZYDIS_{prefix}_{item.ToUpperInvariant()},").ConfigureAwait(false);
        }
        await WriterExtensions.WriteMultilineAsync(writer, $@"
    /**
     * Maximum value of this enum.
     */
    ZYDIS_{prefix}_MAX_VALUE = ZYDIS_{prefix}_{items.Last().ToUpperInvariant()},
    /**
     * The minimum number of bits required to represent all values of this enum.
     */
    ZYDIS_{prefix}_REQUIRED_BITS = ZYAN_BITS_TO_REPRESENT(ZYDIS_{prefix}_MAX_VALUE)
}} Zydis{enumName};").ConfigureAwait(false);
    }

    public async Task EmitStringsAsync(StreamWriter writer)
    {
        var tableDeclarationWriter = new DeclarationWriter(writer, true);
        tableDeclarationWriter
            .BeginDeclaration("static const", "char*", $"STR_{enumName.ToUpperInvariant()}[]");
        var initializerListWriter = tableDeclarationWriter.WriteInitializerList().BeginList();
        foreach (var item in items)
        {
            initializerListWriter.WriteString(item);
        }
        initializerListWriter.EndList();
        tableDeclarationWriter.EndDeclaration();
        await writer.WriteLineAsync().ConfigureAwait(false);
    }
}
