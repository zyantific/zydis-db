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
    private static readonly SyntaxDefinition IntelSyntax = new()
    {
        Syntax = Syntax.Intel,
        TypecastSizes = [8, 16, 32, 48, 64, 80, 128, 256, 512],
        PrefixKeywords = new SyntaxPrefixKeywords { Osz16 = "data16", Osz32 = "data32", RexW = "rex64" }
    };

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
        forms.Initialize(registry, [IntelSyntax]);

        var formNumbers = await EmitTextAsync(writer => FormatterFormsEmitter.EmitFormNumbersAsync(writer, registry));
        var formTable = await EmitTextAsync(writer =>
            FormatterFormsEmitter.EmitFormTableAsync(writer, registry, forms, [IntelSyntax]));

        Assert.Contains("#define ZYDIS_FORM_COUNT_LEGACY 1\n", formNumbers, StringComparison.Ordinal);
        Assert.Contains(
            "    /* zzz */ ZYDIS_FORMATTER_FORM(ZYDIS_FORM_SIZE_IMPLIED, ZYAN_TRUE),\n" +
            "    /* ddd */ ZYDIS_FORMATTER_FORM(ZYDIS_FORM_SIZE_IMPLIED, ZYAN_FALSE),\n" +
            "    /* xxx */ ZYDIS_FORMATTER_FORM(ZYDIS_FORM_SIZE_IMPLIED, ZYAN_FALSE),\n" +
            "    /* aaa */ ZYDIS_FORMATTER_FORM(ZYDIS_FORM_SIZE_IMPLIED, ZYAN_FALSE),\n" +
            "    /* aaa */ ZYDIS_FORMATTER_FORM(ZYDIS_FORM_SIZE_NEEDED, ZYAN_FALSE),\n" +
            "#ifndef ZYDIS_DISABLE_AVX512\n" +
            "    /* mmm */ ZYDIS_FORMATTER_FORM(ZYDIS_FORM_SIZE_IMPLIED, ZYAN_FALSE),\n" +
            "#endif\n" +
            "#ifndef ZYDIS_DISABLE_KNC\n" +
            "    /* kkk */ ZYDIS_FORMATTER_FORM(ZYDIS_FORM_SIZE_IMPLIED, ZYAN_FALSE),\n" +
            "#endif\n",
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
