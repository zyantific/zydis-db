using System.Collections.Generic;
using System.Linq;

using Xunit;

using Zydis.Generator.Core.Definitions;
using Zydis.Generator.Core.Definitions.Builder;
using Zydis.Generator.Enums;

namespace Zydis.Generator.Core.Tests;

public sealed class DefinitionRegistryTests
{
    [Fact]
    public void InsertDefinition_SyntaxAnnotationThatDiffers_KeepsARowOfItsOwn()
    {
        var registry = new DefinitionRegistry();
        registry.InsertDefinition(Definition("call", 0x9A,
            new AnnotationSyntax { Names = new Dictionary<Syntax, string> { [Syntax.Att] = "lcall" } }));
        registry.InsertDefinition(Definition("call", 0xE8,
            new AnnotationSyntax { Names = new Dictionary<Syntax, string> { [Syntax.Att] = "call" } }));
        registry.InsertDefinition(Definition("call", 0xFF,
            new AnnotationSyntax { Names = new Dictionary<Syntax, string> { [Syntax.Masm] = "call" } }));
        registry.InsertDefinition(Definition("call", 0xFF, new AnnotationSyntax
        {
            Keywords = new Dictionary<Syntax, IReadOnlyList<SyntaxKeyword>> { [Syntax.Intel] = [SyntaxKeyword.Osz] }
        }));
        registry.InsertDefinition(Definition("call", 0xFF, new AnnotationSyntax
        {
            Keywords = new Dictionary<Syntax, IReadOnlyList<SyntaxKeyword>> { [Syntax.Intel] = [SyntaxKeyword.RexW] }
        }));
        registry.InsertDefinition(Definition("call", 0xFF, new AnnotationSyntax
        {
            OperandOrder = new Dictionary<Syntax, FormOperandOrder> { [Syntax.Att] = FormOperandOrder.Intel }
        }));
        registry.InsertDefinition(Definition("call", 0xFF, new AnnotationSyntax
        {
            OperandOrder = new Dictionary<Syntax, FormOperandOrder> { [Syntax.Masm] = FormOperandOrder.Intel }
        }));
        // The comparer leaves the opcode out, so the two nop definitions share a row.
        registry.InsertDefinition(Definition("nop", 0x90, null));
        registry.InsertDefinition(Definition("nop", 0x91, null));

        Assert.Equal(8, registry[InstructionEncoding.Default].Count());
    }

    private static InstructionDefinition Definition(string mnemonic, byte opcode, AnnotationSyntax? annotation)
    {
        return new InstructionDefinition
        {
            Mnemonic = mnemonic,
            Opcode = opcode,
            MetaInfo = new InstructionMetaInfo(),
            Annotations = annotation is null ? null : [annotation]
        };
    }
}
