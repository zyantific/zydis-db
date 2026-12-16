using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

using Xunit;

using Zydis.Generator.Core.Definitions;
using Zydis.Generator.Core.Definitions.Builder;
using Zydis.Generator.Core.Definitions.Emitters;
using Zydis.Generator.Enums;

namespace Zydis.Generator.Core.Tests;

public sealed class FormatterFormsEmitterTests
{
    [Fact]
    public async Task Emit_RowsOfEachTable_StandAtTheirFormNumbers()
    {
        var registry = new DefinitionRegistry();
        registry.InsertDefinition(Definition("zzz", [Stack()], InstructionEncoding.Default, [("mode", "!64")]));
        registry.InsertDefinition(Definition("zzz", [Stack()], InstructionEncoding.Default, [("mode", "64")]));
        registry.InsertDefinition(Definition("ddd", [], InstructionEncoding.AMD3DNOW));
        registry.InsertDefinition(Definition("xxx", [], InstructionEncoding.XOP));
        registry.InsertDefinition(Definition("aaa", [Mem(2, 4, 8)], InstructionEncoding.VEX));
        // InstructionDefinitionTableComparer puts the shorter list of operands first, so GetDefinitionId gives this
        // row the index 0 and the `aaa` with the memory operand the index 1.
        registry.InsertDefinition(Definition("aaa", [], InstructionEncoding.VEX));
        registry.InsertDefinition(Definition("mmm", [], InstructionEncoding.EVEX));
        registry.InsertDefinition(Definition("kkk", [], InstructionEncoding.MVEX));

        var forms = new FormatterFormRegistry();
        forms.Initialize(registry, [TestSyntaxes.Intel]);
        var names = new MnemonicNameRegistry();
        names.Initialize(registry, forms, [TestSyntaxes.Intel]);

        var formNumbers = await EmitTextAsync(writer => FormatterFormsEmitter.EmitFormNumbersAsync(writer, registry));
        var formTable = await EmitTextAsync(writer =>
            FormatterFormsEmitter.EmitFormTableAsync(writer, registry, forms, names, [TestSyntaxes.Intel]));

        Assert.Contains("#define ZYDIS_FORM_COUNT_LEGACY 1\n", formNumbers, StringComparison.Ordinal);
        Assert.Contains(
            "    /* zzz */ ZYDIS_FORMATTER_FORM(0, ZYAN_FALSE, ZYDIS_FORM_SIZE_IMPLIED, ZYAN_TRUE, ZYAN_FALSE),\n" +
            "    /* ddd */ ZYDIS_FORMATTER_FORM(0, ZYAN_FALSE, ZYDIS_FORM_SIZE_IMPLIED, ZYAN_FALSE, ZYAN_FALSE),\n" +
            "    /* xxx */ ZYDIS_FORMATTER_FORM(0, ZYAN_FALSE, ZYDIS_FORM_SIZE_IMPLIED, ZYAN_FALSE, ZYAN_FALSE),\n" +
            "    /* aaa */ ZYDIS_FORMATTER_FORM(0, ZYAN_FALSE, ZYDIS_FORM_SIZE_IMPLIED, ZYAN_FALSE, ZYAN_FALSE),\n" +
            "    /* aaa */ ZYDIS_FORMATTER_FORM(0, ZYAN_FALSE, ZYDIS_FORM_SIZE_NEEDED, ZYAN_FALSE, ZYAN_FALSE),\n" +
            "#ifndef ZYDIS_DISABLE_AVX512\n" +
            "    /* mmm */ ZYDIS_FORMATTER_FORM(0, ZYAN_FALSE, ZYDIS_FORM_SIZE_IMPLIED, ZYAN_FALSE, ZYAN_FALSE),\n" +
            "#endif\n" +
            "#ifndef ZYDIS_DISABLE_KNC\n" +
            "    /* kkk */ ZYDIS_FORMATTER_FORM(0, ZYAN_FALSE, ZYDIS_FORM_SIZE_IMPLIED, ZYAN_FALSE, ZYAN_FALSE),\n" +
            "#endif\n",
            formTable, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmitFormTable_FarJump_HoldsItsArgumentsInTheOrderOfTheSyntaxes()
    {
        var registry = new DefinitionRegistry();
        var nearJump = Definition("jmp", [Rel(2, 4, 4)], InstructionEncoding.Default);
        var farJump = Definition("jmp", [Mem(4, 6, 10)], InstructionEncoding.Default) with
        {
            Annotations =
            [
                new AnnotationSyntax
                {
                    Names = new Dictionary<Syntax, string> { [Syntax.Att] = "ljmp{sz:prefix_osz}" },
                    Keywords = new Dictionary<Syntax, IReadOnlyList<SyntaxKeyword>>
                    {
                        [Syntax.Intel] = [SyntaxKeyword.Osz, SyntaxKeyword.RexW],
                        [Syntax.Att] = [SyntaxKeyword.RexW],
                        [Syntax.Masm] = [SyntaxKeyword.Osz, SyntaxKeyword.RexW]
                    }
                }
            ]
        };
        registry.InsertDefinition(nearJump);
        registry.InsertDefinition(farJump);

        var forms = new FormatterFormRegistry();
        forms.Initialize(registry, TestSyntaxes.All);
        var names = new MnemonicNameRegistry();
        names.Initialize(registry, forms, TestSyntaxes.All);

        var formTable = await EmitTextAsync(writer =>
            FormatterFormsEmitter.EmitFormTableAsync(writer, registry, forms, names, TestSyntaxes.All));

        Assert.Contains(
            "    /* jmp */ ZYDIS_FORMATTER_FORM(1, ZYAN_FALSE, ZYDIS_FORM_SIZE_NEEDED, ZYAN_TRUE, ZYAN_TRUE, " +
            "ZYDIS_FORM_SIZE_IMPLIED, ZYAN_FALSE, ZYAN_TRUE, ZYAN_FALSE, ZYAN_TRUE, ZYAN_TRUE),\n",
            formTable, StringComparison.Ordinal);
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
        InstructionEncoding encoding, (string Key, string Value)[]? filters = null)
    {
        return new InstructionDefinition
        {
            Mnemonic = mnemonic,
            Opcode = 0,
            Encoding = encoding,
            Operands = operands,
            Pattern = filters?.ToDictionary(f => f.Key, f => JsonStringElement(f.Value)),
            MetaInfo = new InstructionMetaInfo()
        };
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

    private static InstructionOperand Rel(int width16, int width32, int width64)
    {
        return new InstructionOperand
        {
            Type = OperandType.REL,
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

    // JsonSerializer.SerializeToElement needs a JsonTypeInfo here, since reflection-based serialization is disabled
    // for this codebase.
    private static JsonElement JsonStringElement(string value)
    {
        using var document = JsonDocument.Parse($"\"{JsonEncodedText.Encode(value)}\"");
        return document.RootElement.Clone();
    }
}
