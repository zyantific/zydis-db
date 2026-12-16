using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;

using Xunit;

using Zydis.Generator.Core.Definitions;
using Zydis.Generator.Core.Definitions.Builder;
using Zydis.Generator.Core.Definitions.Emitters;
using Zydis.Generator.Enums;

namespace Zydis.Generator.Core.Tests;

public sealed class MnemonicNamesEmitterTests
{
    [Fact]
    public async Task EmitNames_NameOfAMnemonicAndOfASlot_StandsOnceAtItsOffset()
    {
        var names = Derive(
            Definition("aaa", []),
            Definition("movq", [new InstructionOperand { Type = OperandType.XMM }, Mem(8, 8, 8)]),
            Definition("mov", [Mem(2, 4, 8), new InstructionOperand { Type = OperandType.IMM }]));

        var text = await EmitTextAsync(writer => MnemonicNamesEmitter.EmitNamesAsync(writer, names));

        Assert.Contains(
            "const ZyanU8 MNEMONIC_POOL[] =\n" +
            "{\n" +
            "    /* 0x0000 */ 7, 'i', 'n', 'v', 'a', 'l', 'i', 'd', '\\0',\n" +
            "    /* 0x0009 */ 3, 'a', 'a', 'a', '\\0',\n" +
            "    /* 0x000E */ 3, 'm', 'o', 'v', '\\0',\n" +
            "    /* 0x0013 */ 4, 'm', 'o', 'v', 'q', '\\0',\n" +
            "    /* 0x0019 */ 4, 'm', 'o', 'v', 'l', '\\0',\n" +
            "    /* 0x001F */ 4, 'm', 'o', 'v', 'w', '\\0',\n" +
            "};\n",
            text, StringComparison.Ordinal);
        Assert.Contains(
            "    /* 0 mov */ 0x000E, 0x000E, 0x001F, 0x0019, 0x0013, 0x000E, 0x000E, 0x000E, 0x000E,\n",
            text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmitTables_PlainAndVaryingNames_TakeAnOffsetOrARecordAndAChildTakesItsParentsEntry()
    {
        var names = Derive(
            Definition("ret", [Stack()], OperandSizeMap.Force64),
            Definition("ret", [Stack(), Stack()], annotation: Names(Syntax.Intel, "retf{sz:osz}")),
            Definition("cdqe", [], annotation: Names(Syntax.Att, "cltq")));

        var canonical = await EmitTextAsync(writer => MnemonicNamesEmitter.EmitNamesAsync(writer, names));
        var formatter = await EmitTextAsync(writer => MnemonicNamesEmitter.EmitFormatterTablesAsync(writer, names));

        Assert.Contains(
            "const ZydisMnemonicRecord MNEMONIC_RECORDS[] =\n" +
            "{\n" +
            "    /* 0 ret */ ZYDIS_MNEMONIC_RECORD(ZYDIS_MNEMONIC_SELECT_ONE, 0),\n" +
            "    /* 1 ret */ ZYDIS_MNEMONIC_RECORD(ZYDIS_MNEMONIC_SELECT_OSZ, 1),\n" +
            "    /* 2 ret */ ZYDIS_MNEMONIC_RECORD(ZYDIS_MNEMONIC_SELECT_MEMORY, 5),\n" +
            "    /* 3 ret */ ZYDIS_MNEMONIC_RECORD(ZYDIS_MNEMONIC_SELECT_MEMORY, 14),\n" +
            "};\n",
            canonical, StringComparison.Ordinal);
        Assert.Contains(
            "const ZyanU16 MNEMONIC_NAMES_INTEL[] =\n" +
            "{\n" +
            "    /* invalid */ ZYDIS_MNEMONIC_NAME(0x0000),\n" +
            "    /* cdqe */ ZYDIS_MNEMONIC_NAME(0x0009),\n" +
            "    /* ret */ ZYDIS_MNEMONIC_NAME_RECORD(0),\n" +
            "};\n",
            canonical, StringComparison.Ordinal);
        Assert.Equal(
            "const ZyanU16 MNEMONIC_NAMES_ATT[] =\n" +
            "{\n" +
            "    /* invalid */ ZYDIS_MNEMONIC_NAME(0x0000),\n" +
            "    /* cdqe */ ZYDIS_MNEMONIC_NAME(0x0014),\n" +
            "    /* ret */ ZYDIS_MNEMONIC_NAME_RECORD(2),\n" +
            "};\n" +
            "\n" +
            "const ZyanU16 MNEMONIC_NAMES_MASM[] =\n" +
            "{\n" +
            "    /* invalid */ ZYDIS_MNEMONIC_NAME(0x0000),\n" +
            "    /* cdqe */ ZYDIS_MNEMONIC_NAME(0x0009),\n" +
            "    /* ret */ ZYDIS_MNEMONIC_NAME_RECORD(0),\n" +
            "};\n",
            formatter);
    }

    private static MnemonicNameRegistry Derive(params InstructionDefinition[] definitions)
    {
        var registry = new DefinitionRegistry();
        foreach (var definition in definitions)
        {
            registry.InsertDefinition(definition);
        }

        var forms = new FormatterFormRegistry();
        forms.Initialize(registry, TestSyntaxes.All);
        var names = new MnemonicNameRegistry();
        names.Initialize(registry, forms, TestSyntaxes.All);
        return names;
    }

    private static async Task<string> EmitTextAsync(Func<StreamWriter, Task> emit)
    {
        using var stream = new MemoryStream();
        using var writer = new StreamWriter(stream) { NewLine = "\n" };
        await emit(writer).ConfigureAwait(false);
        await writer.FlushAsync().ConfigureAwait(false);

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static InstructionDefinition Definition(string mnemonic, IReadOnlyList<InstructionOperand> operands,
        OperandSizeMap opsizeMap = OperandSizeMap.Default, AnnotationSyntax? annotation = null)
    {
        return new InstructionDefinition
        {
            Mnemonic = mnemonic,
            Opcode = 0,
            OpsizeMap = opsizeMap,
            Operands = operands,
            MetaInfo = new InstructionMetaInfo(),
            Annotations = annotation is null ? null : [annotation]
        };
    }

    private static AnnotationSyntax Names(Syntax syntax, string name)
    {
        return new AnnotationSyntax { Names = new Dictionary<Syntax, string> { [syntax] = name } };
    }

    private static InstructionOperand Mem(int width16, int width32, int width64)
    {
        return new InstructionOperand
        {
            Type = OperandType.MEM,
            Width16 = width16,
            Width32 = width32,
            Width64 = width64
        };
    }

    private static InstructionOperand Stack()
    {
        return new InstructionOperand
        {
            Type = OperandType.ImplicitMem,
            IsVisible = false,
            Width16 = 2,
            Width32 = 4,
            Width64 = 8
        };
    }
}
