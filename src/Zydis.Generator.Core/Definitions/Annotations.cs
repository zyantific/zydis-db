using System.Collections.Generic;
using System.Text.Json.Serialization;

using Zydis.Generator.Core.Serialization;
using Zydis.Generator.Enums;

namespace Zydis.Generator.Core.Definitions;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(AnnotationName), typeDiscriminator: "name")]
[JsonDerivedType(typeof(AnnotationSwappable), typeDiscriminator: "swappable")]
[JsonDerivedType(typeof(AnnotationApxCc), typeDiscriminator: "apx_cc")]
[JsonDerivedType(typeof(AnnotationDecodeOnly), typeDiscriminator: "decode_only")]
[JsonDerivedType(typeof(AnnotationSyntax), typeDiscriminator: "syntax")]
public abstract class Annotation
{

}

public class AnnotationName : Annotation
{
    public required string Name { get; set; }
}

public class AnnotationSwappable : Annotation
{
    public required string Next { get; set; }
}

public class AnnotationApxCc : Annotation
{

}

/// <summary>
/// The encoder never uses a definition that carries this annotation.
/// </summary>
public class AnnotationDecodeOnly : Annotation
{

}

/// <summary>
/// How the formatter syntaxes spell the form of the definition, where a syntax spells it other than by its mnemonic,
/// and the keyword flags of the form that the generator does not derive.
/// </summary>
public class AnnotationSyntax : Annotation
{
    /// <summary>
    /// The name template of the form in a syntax.
    /// </summary>
    public IReadOnlyDictionary<Syntax, string>? Names { get; set; }

    /// <summary>
    /// The keywords whose flag the form takes in a syntax, for that syntax alone.
    /// </summary>
    public IReadOnlyDictionary<Syntax, IReadOnlyList<SyntaxKeyword>>? Keywords { get; set; }

    /// <summary>
    /// The syntaxes with a reversed operand order that print the operands of the form from the first to the last.
    /// </summary>
    public IReadOnlyDictionary<Syntax, FormOperandOrder>? OperandOrder { get; set; }
}

/// <summary>
/// A keyword that a syntax prints in front of the instruction for a prefix that its text does not show otherwise.
/// </summary>
[JsonConverter(typeof(SnakeCaseStringEnumConverter<SyntaxKeyword>))]
public enum SyntaxKeyword
{
    /// <summary>
    /// The keyword for a 66H prefix that selects the operand size.
    /// </summary>
    Osz,

    /// <summary>
    /// The keyword for a REX.W prefix.
    /// </summary>
    RexW
}

/// <summary>
/// The order in which a syntax with a reversed operand order prints the operands of a form.
/// </summary>
[JsonConverter(typeof(SnakeCaseStringEnumConverter<FormOperandOrder>))]
public enum FormOperandOrder
{
    /// <summary>
    /// From the first operand to the last, as Intel syntax prints them.
    /// </summary>
    Intel
}
