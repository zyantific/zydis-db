using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Zydis.Generator.Core.Serialization;
using Zydis.Generator.Enums;

namespace Zydis.Generator.Core.Definitions.Builder;

public class FormatterStringsRegistry
{
    public readonly List<FormatterStringDefinition> Definitions = [];

    public async Task ReadAsync(string filename, CancellationToken cancellationToken = default)
    {
        await foreach (var definition in DefinitionReader.ReadAsync<FormatterStringDefinition>(filename, cancellationToken).ConfigureAwait(false))
        {
            Definitions.Add(definition);
        }
    }

    internal void AddPrefixKeywords(IEnumerable<SyntaxDefinition> syntaxes)
    {
        foreach (var syntax in syntaxes)
        {
            if (syntax.PrefixKeywords is not { } keywords)
            {
                continue;
            }

            var suffix = syntax.Syntax.ToString().ToLowerInvariant();
            Definitions.Add(CreatePrefixKeyword($"pref_osz16_{suffix}", keywords.Osz16));
            Definitions.Add(CreatePrefixKeyword($"pref_osz32_{suffix}", keywords.Osz32));
            Definitions.Add(CreatePrefixKeyword($"pref_rex_w_{suffix}", keywords.RexW));
        }
    }

    // A keyword is a prefix like `lock`, so it carries the space that separates it from the mnemonic.
    private static FormatterStringDefinition CreatePrefixKeyword(string name, string keyword)
    {
        return new FormatterStringDefinition
        {
            Name = name,
            Tokens =
            [
                new FormatterStringToken { Value = keyword, Type = TokenType.Prefix },
                new FormatterStringToken { Value = " ", Type = TokenType.Whitespace }
            ]
        };
    }
}
