using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

using Xunit;

using Zydis.Generator.Core.Definitions;
using Zydis.Generator.Core.Definitions.Builder;
using Zydis.Generator.Enums;

namespace Zydis.Generator.Core.Tests;

public sealed class FormatterFormRegistryTests
{
    [Fact]
    public void GetSizeDecision_RegisterThatFollowsTheSize_ImpliesIt()
    {
        var mov = Definition("mov", [Mem(2, 4, 8), Operand(OperandType.GPR16_32_64)]);
        var crc32 = Definition("crc32", [Operand(OperandType.GPR32_32_64), Mem(2, 4, 8)]);
        var inc = Definition("inc", [Mem(2, 4, 8)]);

        var forms = Derive(mov, crc32, inc);

        Assert.Equal(SizeDecision.Implied, forms.GetSizeDecision(Syntax.Intel, mov));
        Assert.Equal(SizeDecision.Needed, forms.GetSizeDecision(Syntax.Intel, crc32));
        Assert.Equal(SizeDecision.Needed, forms.GetSizeDecision(Syntax.Intel, inc));
    }

    [Fact]
    public void GetSizeDecision_ModeAndOperandSizeFilters_KeepInstancesApart()
    {
        var lgdt64 = Definition("lgdt", [Mem(10)], filters: [("mode", "64")]);
        var lgdt = Definition("lgdt", [Mem(6)], filters: [("mode", "!64")]);
        var bound16 = Definition("bound", [Operand(OperandType.GPR16_32_64), Mem(4)],
            filters: [("operand_size", "16")]);
        var bound32 = Definition("bound", [Operand(OperandType.GPR16_32_64), Mem(8)],
            filters: [("operand_size", "32")]);

        var forms = Derive(lgdt64, lgdt, bound16, bound32);

        Assert.Equal(SizeDecision.Implied, forms.GetSizeDecision(Syntax.Intel, lgdt64));
        Assert.Equal(SizeDecision.Implied, forms.GetSizeDecision(Syntax.Intel, lgdt));
        Assert.Equal(SizeDecision.Implied, forms.GetSizeDecision(Syntax.Intel, bound16));
        Assert.Equal(SizeDecision.Implied, forms.GetSizeDecision(Syntax.Intel, bound32));
    }

    [Fact]
    public void GetSizeDecision_DefinitionsOfOneRow_AddUp()
    {
        // The registry keeps the first definition of a row. With the definition under `mode: !64` first, the filters
        // of the kept definition alone give the row no instance in 64-bit mode.
        var single = Definition("vcvtsi2sd", [Operand(OperandType.XMM), Operand(OperandType.XMM), Mem(4)],
            InstructionEncoding.VEX, filters: [("mode", "!64")]);
        var single64 = Definition("vcvtsi2sd", [Operand(OperandType.XMM), Operand(OperandType.XMM), Mem(4)],
            InstructionEncoding.VEX, filters: [("mode", "64"), ("rex_w", "0")]);
        var quad = Definition("vcvtsi2sd", [Operand(OperandType.XMM), Operand(OperandType.XMM), Mem(8)],
            InstructionEncoding.VEX, filters: [("mode", "64"), ("rex_w", "1")]);

        var forms = Derive(single, single64, quad);

        Assert.Equal(SizeDecision.Needed, forms.GetSizeDecision(Syntax.Intel, single));
        Assert.Equal(SizeDecision.Needed, forms.GetSizeDecision(Syntax.Intel, quad));
    }

    [Fact]
    public void GetSizeDecision_MemoryOperandWithoutWidth_TakesItsSizeFromTheVectorLength()
    {
        var broadcast64 = new InstructionEvexInfo
        {
            TupleType = EvexTupleType.FV,
            Functionality = EvexFunctionality.BC,
            ElementSize = EvexElementSize.E64
        };
        var broadcast32 = broadcast64 with { ElementSize = EvexElementSize.E32 };

        var vcvtpd2ps128 = Definition("vcvtpd2ps", [Operand(OperandType.XMM), Mem(0)], InstructionEncoding.EVEX,
            filters: [("vector_length", "128")], evex: broadcast64, isaSet: "AVX512F_128");
        var vcvtpd2ps256 = Definition("vcvtpd2ps", [Operand(OperandType.XMM), Mem(0)], InstructionEncoding.EVEX,
            filters: [("vector_length", "256")], evex: broadcast64, isaSet: "AVX512F_256");
        var vaddps = Definition("vaddps", [Operand(OperandType.ZMM), Operand(OperandType.ZMM), Mem(0)],
            InstructionEncoding.EVEX, filters: [("vector_length", "512")], evex: broadcast32);
        var vcvtps2pdEvex = Definition("vcvtps2pd", [Operand(OperandType.XMM), Mem(0)], InstructionEncoding.EVEX,
            filters: [("vector_length", "128")], evex: new InstructionEvexInfo { TupleType = EvexTupleType.HV });
        var vcvtps2pdVex = Definition("vcvtps2pd", [Operand(OperandType.XMM), Mem(8)], InstructionEncoding.VEX);

        var forms = Derive(vcvtpd2ps128, vcvtpd2ps256, vaddps, vcvtps2pdEvex, vcvtps2pdVex);

        Assert.Equal(SizeDecision.Needed, forms.GetSizeDecision(Syntax.Intel, vcvtpd2ps128));
        Assert.Equal(SizeDecision.Needed, forms.GetSizeDecision(Syntax.Intel, vcvtpd2ps256));
        Assert.Equal(SizeDecision.Implied, forms.GetSizeDecision(Syntax.Intel, vaddps));
        Assert.Equal(SizeDecision.Implied, forms.GetSizeDecision(Syntax.Intel, vcvtps2pdEvex));
        Assert.Equal(SizeDecision.Implied, forms.GetSizeDecision(Syntax.Intel, vcvtps2pdVex));
    }

    [Fact]
    public void GetSizeDecision_MvexRow_IsNoSiblingOfAnEvexRow()
    {
        var evex = Definition("vmovaps", [Operand(OperandType.ZMM), Mem(64)], InstructionEncoding.EVEX);
        var mvex = Definition("vmovaps", [Operand(OperandType.ZMM), Mem(0)], InstructionEncoding.MVEX);

        var forms = Derive(evex, mvex);

        Assert.Equal(SizeDecision.Implied, forms.GetSizeDecision(Syntax.Intel, evex));
        Assert.Equal(SizeDecision.Implied, forms.GetSizeDecision(Syntax.Intel, mvex));
    }

    [Fact]
    public void GetSizeDecision_NamesOfTheSyntax_DecideIt()
    {
        var movsxByte = Definition("movsx", [Operand(OperandType.GPR16_32_64), Mem(1)],
            annotation: Names(Syntax.Att, "movsb{sz:osz}"));
        var movsxWord = Definition("movsx", [Operand(OperandType.GPR16_32_64), Mem(2)],
            annotation: Names(Syntax.Att, "movs{sz:osz:word_source}"));

        var forms = Derive(movsxByte, movsxWord);

        Assert.Equal(SizeDecision.Needed, forms.GetSizeDecision(Syntax.Intel, movsxByte));
        Assert.Equal(SizeDecision.Needed, forms.GetSizeDecision(Syntax.Intel, movsxWord));
        Assert.Equal(SizeDecision.Implied, forms.GetSizeDecision(Syntax.Att, movsxByte));
        Assert.Equal(SizeDecision.Implied, forms.GetSizeDecision(Syntax.Att, movsxWord));
    }

    [Fact]
    public void GetSizeDecision_NeededRowWhoseMapGives64BitsIn64BitMode_IsDefaulted()
    {
        var push = Definition("push", [Mem(2, 4, 8), Stack()], opsizeMap: OperandSizeMap.Default64);
        var inc = Definition("inc", [Mem(2, 4, 8)]);

        var forms = Derive(push, inc);

        Assert.Equal(SizeDecision.Defaulted, forms.GetSizeDecision(Syntax.Intel, push));
        Assert.Equal(SizeDecision.Needed, forms.GetSizeDecision(Syntax.Intel, inc));
        Assert.Equal(SizeDecision.Defaulted, forms.GetSizeDecision(Syntax.Att, push));
        Assert.Equal(SizeDecision.Needed, forms.GetSizeDecision(Syntax.Att, inc));
    }

    [Fact]
    public void HasOperandSizeFlag_HiddenOperandThatFollowsTheSize_SetsTheFlagWhereTheTextShowsNoSize()
    {
        var ret = Definition("ret", [Stack()]);
        var nop = Definition("nop", []);
        var pushRegister = Definition("push", [Operand(OperandType.GPR16_32_64), Stack()]);
        var pushMemory = Definition("push", [Mem(2, 4, 8), Stack()]);

        var forms = Derive(ret, nop, pushRegister, pushMemory);

        Assert.True(forms.HasOperandSizeFlag(Syntax.Intel, ret));
        Assert.False(forms.HasOperandSizeFlag(Syntax.Intel, nop));
        Assert.False(forms.HasOperandSizeFlag(Syntax.Intel, pushRegister));
        Assert.False(forms.HasOperandSizeFlag(Syntax.Intel, pushMemory));
    }

    [Fact]
    public void HasOperandSizeFlag_RowsThatOperandSizeTellsApart_ShareTheFlagWhereNoWordNamesTheSize()
    {
        var fnstenv16 = Definition("fnstenv", [Mem(14)], filters: [("operand_size", "16")]);
        var fnstenv32 = Definition("fnstenv", [Mem(28)], filters: [("operand_size", "!16")]);
        var fxyz16 = Definition("fxyz", [Mem(2)], filters: [("operand_size", "16")]);
        var fxyz32 = Definition("fxyz", [Mem(4)], filters: [("operand_size", "!16")]);

        var forms = Derive(fnstenv16, fnstenv32, fxyz16, fxyz32);

        Assert.True(forms.HasOperandSizeFlag(Syntax.Intel, fnstenv16));
        Assert.True(forms.HasOperandSizeFlag(Syntax.Intel, fnstenv32));
        Assert.False(forms.HasOperandSizeFlag(Syntax.Intel, fxyz16));
        Assert.False(forms.HasOperandSizeFlag(Syntax.Intel, fxyz32));
    }

    [Fact]
    public void HasOperandSizeFlag_MapOfTheRow_DecidesWhether66HChangesTheSize()
    {
        var one = Definition("one", [Stack()], opsizeMap: OperandSizeMap.Force64, filters: [("mode", "64")]);
        var two = Definition("two", [Stack()], opsizeMap: OperandSizeMap.Default64, filters: [("mode", "64")]);
        var three = Definition("three", [Stack()], opsizeMap: OperandSizeMap.Default64,
            filters: [("mode", "64"), ("rex_w", "1")]);

        var forms = Derive(one, two, three);

        Assert.False(forms.HasOperandSizeFlag(Syntax.Intel, one));
        Assert.True(forms.HasOperandSizeFlag(Syntax.Intel, two));
        Assert.False(forms.HasOperandSizeFlag(Syntax.Intel, three));
    }

    [Fact]
    public void HasOperandSizeFlag_ScalingRegisterOfOneSizeAtBothOperandSizes_SetsNoFlag()
    {
        var register = new InstructionOperand
        {
            Type = OperandType.GPR32_32_64,
            Width16 = 4,
            Width32 = 4,
            Width64 = 8
        };
        var bextr = Definition("bextr", [register], InstructionEncoding.XOP);

        var forms = Derive(bextr);

        Assert.False(forms.HasOperandSizeFlag(Syntax.Intel, bextr));
    }

    [Fact]
    public void HasOperandSizeFlag_NameOfTheSyntax_ClearsTheFlagAndAKeywordHoldsForItsSyntaxAlone()
    {
        var push = Definition("push", [Imm(2, 4, 4), Stack()], opsizeMap: OperandSizeMap.Default64,
            annotation: Names(Syntax.Masm, "push{sz:prefix_osz}"));
        var pushf = Definition("pushf", [Stack()], filters: [("operand_size", "16")],
            annotation: new AnnotationSyntax
            {
                Keywords = new Dictionary<Syntax, IReadOnlyList<SyntaxKeyword>> { [Syntax.Intel] = [SyntaxKeyword.Osz] }
            });

        var forms = Derive(out var names, push, pushf);

        Assert.True(forms.HasOperandSizeFlag(Syntax.Intel, push));
        Assert.False(forms.HasOperandSizeFlag(Syntax.Masm, push));
        Assert.Equal(["push", "pushd", "pushw"], GetNames(names, Syntax.Masm, push));
        Assert.True(forms.HasOperandSizeFlag(Syntax.Intel, pushf));
        Assert.False(forms.HasOperandSizeFlag(Syntax.Masm, pushf));
    }

    [Fact]
    public void Initialize_SilentRow_TakesALetterOrWithARelativeOperandTheKeyword()
    {
        var ret = Definition("ret", [Stack()], opsizeMap: OperandSizeMap.Force64, filters: [("mode", "!64")]);
        var jz = Definition("jz", [Rel(2, 4, 4)], filters: [("mode", "!64")]);

        var forms = Derive(out var names, ret, jz);

        Assert.Equal(SizeDecision.Defaulted, forms.GetSizeDecision(Syntax.Att, ret));
        Assert.False(forms.HasOperandSizeFlag(Syntax.Att, ret));
        Assert.Equal(["ret", "retl", "retw"], GetNames(names, Syntax.Att, ret));
        Assert.True(forms.HasOperandSizeFlag(Syntax.Att, jz));
        Assert.Equal(["jz"], GetNames(names, Syntax.Att, jz));
    }

    [Fact]
    public void Initialize_NameFromTheParent_KeepsTheLettersOfTheParent()
    {
        var ret = Definition("ret", [Stack()], opsizeMap: OperandSizeMap.Force64);
        var retf = Definition("ret", [Stack(), Stack()], annotation: Names(Syntax.Intel, "retf{sz:osz}"));

        Derive(out var names, ret, retf);

        Assert.Equal(["retf", "retfq"], GetNames(names, Syntax.Masm, retf));
    }

    [Fact]
    public void Initialize_RowsOfAMnemonicThatWritesTheSize_ShareOneDerivedRecord()
    {
        var incRegister = Definition("inc", [Operand(OperandType.GPR16_32_64)]);
        var incMemory = Definition("inc", [Mem(2, 4, 8)]);

        Derive(out var names, incRegister, incMemory);

        var record = GetRecord(names, Syntax.Att, incMemory);
        Assert.Same(record, GetRecord(names, Syntax.Att, incRegister));
        Assert.Equal(MnemonicSelector.Memory, record.Selector);
        Assert.Equal(["inc", "inc", "incw", "incl", "incq", "inc", "inc", "inc", "inc"], record.Names);
    }

    [Fact]
    public void Initialize_KeywordFlag_StandsForItsPrefixInTheNames()
    {
        var ljmp = Definition("jmp", [Mem(4, 6, 10)], annotation: new AnnotationSyntax
        {
            Names = new Dictionary<Syntax, string> { [Syntax.Att] = "ljmp{sz:prefix_osz}" },
            Keywords = new Dictionary<Syntax, IReadOnlyList<SyntaxKeyword>> { [Syntax.Att] = [SyntaxKeyword.RexW] }
        });

        Derive(out var names, ljmp);

        Assert.Equal(["ljmp", "ljmpl", "ljmpw"], GetNames(names, Syntax.Att, ljmp));
    }

    [Fact]
    public void Initialize_DerivedName_TakesTheLetterSetOfItsMemoryOperand()
    {
        var broadcast = new InstructionEvexInfo
        {
            TupleType = EvexTupleType.FV,
            Functionality = EvexFunctionality.BC,
            ElementSize = EvexElementSize.E64
        };

        var fild = Definition("fild", [Mem(2, ElementType.INT16)], category: "X87_ALU");
        var vcvtpd2ps = Definition("vcvtpd2ps", [Operand(OperandType.XMM), Mem(0)], InstructionEncoding.EVEX,
            filters: [("vector_length", "128")], evex: broadcast, isaSet: "AVX512F_128");

        Derive(out var names,
            fild,
            Definition("fild", [Mem(4, ElementType.INT32)], category: "X87_ALU"),
            Definition("fild", [Mem(8, ElementType.INT64)], category: "X87_ALU"),
            vcvtpd2ps,
            Definition("vcvtpd2ps", [Operand(OperandType.XMM), Mem(0)], InstructionEncoding.EVEX,
                filters: [("vector_length", "256")], evex: broadcast, isaSet: "AVX512F_256"));

        Assert.Equal(["fild", "fildl", "fildll", "filds"], GetNames(names, Syntax.Att, fild));
        Assert.Equal(["vcvtpd2ps", "vcvtpd2psx", "vcvtpd2psy"], GetNames(names, Syntax.Att, vcvtpd2ps));
    }

    [Fact]
    public void Initialize_SourcesOfTheOperandAndAddressSize_GiveTheirOwnLetters()
    {
        var lret = Definition("ret", [Stack(), Stack()], filters: [("mode", "64")],
            annotation: Names(Syntax.Att, "lret{sz:osz}"));
        var call = Definition("call", [Rel(2, 4, 4), Stack()], opsizeMap: OperandSizeMap.Default64,
            annotation: Names(Syntax.Att, "call{sz:prefix_osz}"));
        var mov = Definition("mov", [Operand(OperandType.ImplicitReg), Moffs(1)], filters: [("rex_w", "0")],
            annotation: Names(Syntax.Att, "mov{sz:asz:abs}"));

        Derive(out var names, lret, call, mov);

        var lretRecord = GetRecord(names, Syntax.Att, lret);
        var callRecord = GetRecord(names, Syntax.Att, call);
        var movRecord = GetRecord(names, Syntax.Att, mov);
        Assert.Equal(MnemonicSelector.Osz, lretRecord.Selector);
        Assert.Equal(["lret", "lretw", "lretl", "lretq"], lretRecord.Names);
        Assert.Equal(MnemonicSelector.OszPrefix, callRecord.Selector);
        Assert.Equal(["call", "callw", "calll", "call"], callRecord.Names);
        Assert.Equal(MnemonicSelector.Asz, movRecord.Selector);
        Assert.Equal(["mov", "mov", "mov", "movabs"], movRecord.Names);
    }

    [Fact]
    public void Initialize_NameThatTheGeneratorCannotRead_Throws()
    {
        var mov = Definition("mov", [Mem(2, 4, 8), Operand(OperandType.GPR16_32_64)],
            annotation: Names(Syntax.Att, "mov{sz:size}"));
        var fild = Definition("fild", [Mem(2, 4, 8)], annotation: Names(Syntax.Att, "fild{sz:x87_real}"));

        var unknownSource = Assert.Throws<InvalidDataException>(() => Derive(mov));
        var setWithoutSource = Assert.Throws<InvalidDataException>(() => Derive(fild));

        Assert.Contains("mov", unknownSource.Message, StringComparison.Ordinal);
        Assert.Contains("fild", setWithoutSource.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Initialize_RowWithTwoMemoryOperands_Throws()
    {
        var pair = Definition("pair", [Mem(4), Mem(4)]);

        var exception = Assert.Throws<InvalidDataException>(() => Derive(pair));

        Assert.Contains("pair", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Initialize_MemoryOperandWithoutWidthOutsideTheVectorTables_Throws()
    {
        var bare = Definition("bare", [Mem(0)]);

        var exception = Assert.Throws<InvalidDataException>(() => Derive(bare));

        Assert.Contains("bare", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Initialize_RowWithoutInstance_Throws()
    {
        var lone = Definition("lone", [], InstructionEncoding.VEX, filters: [("mode", "!64"), ("rex_w", "1")]);

        var exception = Assert.Throws<InvalidDataException>(() => Derive(lone));

        Assert.Contains("lone", exception.Message, StringComparison.Ordinal);
    }

    private static FormatterFormRegistry Derive(params InstructionDefinition[] definitions)
    {
        return Derive(out _, definitions);
    }

    private static FormatterFormRegistry Derive(out MnemonicNameRegistry names,
        params InstructionDefinition[] definitions)
    {
        var registry = new DefinitionRegistry();
        foreach (var definition in definitions)
        {
            registry.InsertDefinition(definition);
        }

        var forms = new FormatterFormRegistry();
        forms.Initialize(registry, TestSyntaxes.All);
        names = new MnemonicNameRegistry();
        names.Initialize(registry, forms, TestSyntaxes.All);
        return forms;
    }

    // The names of the row in the syntax: the one name of its mnemonic, or the names in the slots of the record of
    // its template, which stands at the first record of the mnemonic plus the template number of the row.
    private static string[] GetNames(MnemonicNameRegistry names, Syntax syntax, InstructionDefinition row)
    {
        var entry = names.Tables[syntax][names.Mnemonics.ToList().IndexOf(row.Mnemonic)];
        return entry.Name is { } name
            ? [name]
            : [.. names.Records[entry.Record + names.GetTemplateNumber(row)].Names
                .Distinct()
                .Order(StringComparer.Ordinal)];
    }

    private static MnemonicRecord GetRecord(MnemonicNameRegistry names, Syntax syntax, InstructionDefinition row)
    {
        var entry = names.Tables[syntax][names.Mnemonics.ToList().IndexOf(row.Mnemonic)];
        return names.Records[entry.Record + names.GetTemplateNumber(row)];
    }

    private static InstructionDefinition Definition(
        string mnemonic, IReadOnlyList<InstructionOperand> operands,
        InstructionEncoding encoding = InstructionEncoding.Default, OperandSizeMap opsizeMap = OperandSizeMap.Default,
        (string Key, string Value)[]? filters = null, InstructionEvexInfo? evex = null, string isaSet = "",
        AnnotationSyntax? annotation = null, string category = "")
    {
        return new InstructionDefinition
        {
            Mnemonic = mnemonic,
            Opcode = 0,
            Encoding = encoding,
            OpsizeMap = opsizeMap,
            Operands = operands,
            Pattern = filters?.ToDictionary(f => f.Key, f => JsonStringElement(f.Value)),
            Evex = evex,
            MetaInfo = new InstructionMetaInfo { Category = category, IsaSet = isaSet },
            Annotations = annotation is null ? null : [annotation]
        };
    }

    private static InstructionOperand Operand(OperandType type)
    {
        return new InstructionOperand { Type = type };
    }

    private static InstructionOperand Mem(int bytes)
    {
        return Mem(bytes, bytes, bytes);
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

    private static InstructionOperand Mem(int bytes, ElementType elementType)
    {
        return new InstructionOperand
        {
            Type = OperandType.MEM,
            ElementType = elementType,
            Width16 = bytes,
            Width32 = bytes,
            Width64 = bytes
        };
    }

    private static InstructionOperand Moffs(int bytes)
    {
        return new InstructionOperand
        {
            Type = OperandType.MOFFS,
            Width16 = bytes,
            Width32 = bytes,
            Width64 = bytes
        };
    }

    private static InstructionOperand Imm(int width16, int width32, int width64)
    {
        return new InstructionOperand
        {
            Type = OperandType.IMM,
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

    private static AnnotationSyntax Names(Syntax syntax, string name)
    {
        return new AnnotationSyntax { Names = new Dictionary<Syntax, string> { [syntax] = name } };
    }

    // JsonSerializer.SerializeToElement needs a JsonTypeInfo here, since reflection-based serialization is disabled
    // for this codebase.
    private static JsonElement JsonStringElement(string value)
    {
        using var document = JsonDocument.Parse($"\"{JsonEncodedText.Encode(value)}\"");
        return document.RootElement.Clone();
    }
}
