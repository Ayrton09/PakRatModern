using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace PakRatModern.Core
{
    /// <summary>
    /// Extrae de un material <c>.vmt</c> los archivos de los que depende.
    ///
    /// Empaquetar el .vmt sin sus .vtf produce el error mas visible de todos: la
    /// textura rosa y negra. Tambien se siguen los <c>include</c>, que apuntan a
    /// otros materiales.
    /// </summary>
    public static class VmtParser
    {
        /// <summary>Parametros cuyo valor es una textura (.vtf).</summary>
        private static readonly HashSet<string> TextureKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "basetexture", "basetexture2", "texture2", "bumpmap", "bumpmap2", "normalmap",
            "envmapmask", "detail", "envmap", "selfillummask", "selfillumtexture", "flowmap",
            "dudvmap", "lightwarptexture", "phongexponenttexture", "iris", "blendmodulatetexture",
            "ambientocclusiontexture", "flashlighttexture", "refracttexture", "reflecttexture",
            "blurtexture", "normalmapalphaenvmapmask", "basetexturenoenvmap",
        };

        /// <summary>Parametros cuyo valor es otro material (.vmt).</summary>
        private static readonly HashSet<string> MaterialKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "bottommaterial", "crackmaterial", "underwateroverlay", "fallbackmaterial",
        };

        private static readonly Regex NumberPattern =
            new Regex(@"^[+-]?(?:\d+(?:\.\d*)?|\.\d+)$", RegexOptions.Compiled);

        private static readonly Regex VectorPattern =
            new Regex(@"^[\{\[]?[+-]?\d+(?:\.\d+)?(?:\s+[+-]?\d+(?:\.\d+)?)+[\}\]]?$", RegexOptions.Compiled);

        private static readonly Regex KeywordPattern =
            new Regex(@"^(env_cubemap|none|null|black|white)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex BareIdentifierPattern =
            new Regex(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled);

        public static IReadOnlyList<string> GetDependencies(string content)
        {
            var refs = new List<string>();
            if (string.IsNullOrWhiteSpace(content)) return refs;

            foreach (var (rawKey, value) in ReadPairs(content))
            {
                if (string.Equals(rawKey, "include", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(rawKey, "#include", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(rawKey, "#base", StringComparison.OrdinalIgnoreCase))
                {
                    AddDependency(refs, value, ".vmt");
                    continue;
                }

                if (rawKey.Length < 2 || rawKey[0] != '$') continue;
                var key = rawKey.Substring(1);

                if (TextureKeys.Contains(key))
                {
                    AddDependency(refs, value, ".vtf");
                }
                else if (MaterialKeys.Contains(key))
                {
                    AddDependency(refs, value, ".vmt");
                }
                else if (LooksLikePath(value))
                {
                    // Parametro desconocido cuyo valor parece una ruta: se asume
                    // textura salvo que declare explicitamente ser un material.
                    var isVmt = value.Trim().Trim('"').EndsWith(".vmt", StringComparison.OrdinalIgnoreCase);
                    AddDependency(refs, value, isVmt ? ".vmt" : ".vtf");
                }
            }

            return refs;
        }

        private static void AddDependency(ICollection<string> refs, string value, string extension)
        {
            if (string.IsNullOrWhiteSpace(value)) return;

            var candidate = value.Trim();
            if (NumberPattern.IsMatch(candidate)) return;
            if (KeywordPattern.IsMatch(candidate)) return;

            // "$reflecttexture" "_rt_WaterReflection" y similares: los crea el motor.
            if (GameReference.IsRenderTarget(candidate)) return;

            if (!candidate.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                candidate += extension;

            var reference = GameReference.Normalize(candidate);
            if (reference == null) return;

            if (!reference.StartsWith("materials/", StringComparison.OrdinalIgnoreCase))
                reference = "materials/" + reference;

            refs.Add(reference);
        }

        /// <summary>
        /// Distingue una ruta de un valor escalar. Los .vmt mezclan ambos en la
        /// misma sintaxis, asi que hay que descartar numeros, vectores tipo
        /// "[1 1 1]", palabras clave y nombres sueltos sin carpeta ni extension.
        /// </summary>
        private static bool LooksLikePath(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return false;

            var candidate = value.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(candidate)) return false;
            if (NumberPattern.IsMatch(candidate)) return false;
            if (VectorPattern.IsMatch(candidate)) return false;
            if (KeywordPattern.IsMatch(candidate)) return false;
            if (BareIdentifierPattern.IsMatch(candidate)) return false;

            return candidate.IndexOfAny(new[] { '/', '\\' }) >= 0
                || candidate.EndsWith(".vmt", StringComparison.OrdinalIgnoreCase)
                || candidate.EndsWith(".vtf", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Pares clave/valor del KeyValues, sin importar como esten repartidos
        /// en lineas. Antes se leia una clave por linea y se perdia todo lo
        /// escrito en la misma linea que una llave (<c>UnlitGeneric { $basetexture "x" }</c>)
        /// o despues de otro parametro.
        /// </summary>
        private static IEnumerable<(string Key, string Value)> ReadPairs(string content)
        {
            var tokens = Tokenize(content);
            for (var i = 0; i < tokens.Count; i++)
            {
                var key = tokens[i];
                if (key.IsBrace || i + 1 >= tokens.Count || tokens[i + 1].IsBrace) continue;

                yield return (key.Text, tokens[i + 1].Text);
                i++;

                // Condicional despues del valor: "$basetexture" "x" [$X360]
                if (i + 1 < tokens.Count && tokens[i + 1].IsCondition) i++;
            }
        }

        private struct Token
        {
            public string Text;
            public bool IsBrace;
            public bool IsCondition;
        }

        private static List<Token> Tokenize(string content)
        {
            var tokens = new List<Token>();
            var i = 0;
            while (i < content.Length)
            {
                var c = content[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }

                if (c == '/' && i + 1 < content.Length && content[i + 1] == '/')
                {
                    while (i < content.Length && content[i] != '\n') i++;
                    continue;
                }

                if (c == '{' || c == '}')
                {
                    tokens.Add(new Token { Text = c.ToString(), IsBrace = true });
                    i++;
                    continue;
                }

                if (c == '"')
                {
                    var end = i + 1;
                    while (end < content.Length && content[end] != '"' && content[end] != '\n') end++;
                    tokens.Add(new Token { Text = content.Substring(i + 1, end - i - 1) });
                    i = end < content.Length && content[end] == '"' ? end + 1 : end;
                    continue;
                }

                var start = i;
                while (i < content.Length && !char.IsWhiteSpace(content[i]) &&
                       content[i] != '"' && content[i] != '{' && content[i] != '}')
                {
                    if (content[i] == '/' && i + 1 < content.Length && content[i + 1] == '/') break;
                    i++;
                }

                var text = content.Substring(start, i - start);
                tokens.Add(new Token
                {
                    Text = text,
                    IsCondition = text.Length > 1 && text[0] == '[' && text[text.Length - 1] == ']',
                });
            }
            return tokens;
        }
    }
}
