using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Zydis.Generator.Core.Definitions.Builder;
using Zydis.Generator.Enums;

namespace Zydis.Generator.Core.Definitions.Emitters;

internal static class MnemonicNamesEmitter
{
    /// <summary>
    /// Writes the pool, the records and the name table of the canonical syntax, the first syntax of the enum.
    /// </summary>
    public static async Task EmitNamesAsync(StreamWriter writer, MnemonicNameRegistry registry)
    {
        var offsets = GetOffsets(registry);

        await writer.WriteLineAsync("const ZyanU8 MNEMONIC_POOL[] =").ConfigureAwait(false);
        await writer.WriteLineAsync("{").ConfigureAwait(false);
        foreach (var name in registry.Pool)
        {
            // The layout of ZydisShortString: the length, the characters and a zero byte.
            var characters = string.Concat(name.Select(character => $"'{character}', "));
            await writer.WriteLineAsync($"    /* 0x{offsets[name]:X4} */ {name.Length}, {characters}'\\0',")
                .ConfigureAwait(false);
        }

        await writer.WriteLineAsync("};").ConfigureAwait(false);
        await writer.WriteLineAsync().ConfigureAwait(false);

        await writer.WriteLineAsync("const ZyanU16 MNEMONIC_RECORD_NAMES[] =").ConfigureAwait(false);
        await writer.WriteLineAsync("{").ConfigureAwait(false);
        foreach (var (record, index) in registry.Records.Select((record, index) => (record, index)))
        {
            var slots = string.Join(", ", record.Names.Select(name => $"0x{offsets[name]:X4}"));
            await writer.WriteLineAsync($"    /* {index} {record.Mnemonic} */ {slots},").ConfigureAwait(false);
        }

        await writer.WriteLineAsync("};").ConfigureAwait(false);
        await writer.WriteLineAsync().ConfigureAwait(false);

        await writer.WriteLineAsync("const ZydisMnemonicRecord MNEMONIC_RECORDS[] =").ConfigureAwait(false);
        await writer.WriteLineAsync("{").ConfigureAwait(false);
        foreach (var (record, index) in registry.Records.Select((record, index) => (record, index)))
        {
            await writer.WriteLineAsync(
                $"    /* {index} {record.Mnemonic} */ ZYDIS_MNEMONIC_RECORD(" +
                $"ZYDIS_MNEMONIC_SELECT_{GetSelectorName(record.Selector)}, {record.FirstSlot}),")
                .ConfigureAwait(false);
        }

        await writer.WriteLineAsync("};").ConfigureAwait(false);
        await writer.WriteLineAsync().ConfigureAwait(false);

        await EmitTableAsync(writer, registry, registry.Tables.Keys.Min(), offsets).ConfigureAwait(false);
    }

    /// <summary>
    /// Writes the name table of each syntax but the canonical one.
    /// </summary>
    public static async Task EmitFormatterTablesAsync(StreamWriter writer, MnemonicNameRegistry registry)
    {
        var offsets = GetOffsets(registry);
        var syntaxes = registry.Tables.Keys.Order().Skip(1).ToList();

        for (var i = 0; i < syntaxes.Count; ++i)
        {
            if (i > 0)
            {
                await writer.WriteLineAsync().ConfigureAwait(false);
            }

            await EmitTableAsync(writer, registry, syntaxes[i], offsets).ConfigureAwait(false);
        }
    }

    private static async Task EmitTableAsync(StreamWriter writer, MnemonicNameRegistry registry, Syntax syntax,
        Dictionary<string, int> offsets)
    {
        await writer.WriteLineAsync($"const ZyanU16 MNEMONIC_NAMES_{syntax.ToZydisString(false)}[] =")
            .ConfigureAwait(false);
        await writer.WriteLineAsync("{").ConfigureAwait(false);
        foreach (var (mnemonic, entry) in registry.Mnemonics.Zip(registry.Tables[syntax]))
        {
            var value = entry.Name is { } name
                ? $"ZYDIS_MNEMONIC_NAME(0x{offsets[name]:X4})"
                : $"ZYDIS_MNEMONIC_NAME_RECORD({entry.Record})";
            await writer.WriteLineAsync($"    /* {mnemonic} */ {value},").ConfigureAwait(false);
        }

        await writer.WriteLineAsync("};").ConfigureAwait(false);
    }

    private static Dictionary<string, int> GetOffsets(MnemonicNameRegistry registry)
    {
        var offsets = new Dictionary<string, int>(System.StringComparer.Ordinal);
        var offset = 0;
        foreach (var name in registry.Pool)
        {
            offsets.Add(name, offset);
            offset += name.Length + 2;
        }

        return offsets;
    }

    private static string GetSelectorName(MnemonicSelector selector)
    {
        return selector switch
        {
            MnemonicSelector.Asz => "ASZ",
            MnemonicSelector.Memory => "MEMORY",
            MnemonicSelector.One => "ONE",
            MnemonicSelector.Osz => "OSZ",
            _ => "OSZ_PREFIX"
        };
    }
}
