using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace PakRatModern.Core
{
    /// <summary>
    /// Extrae los materiales que declara un modelo <c>.mdl</c>.
    ///
    /// Un .mdl no guarda rutas completas: guarda nombres de textura por un lado y
    /// directorios de busqueda por otro, y el motor prueba todas las combinaciones.
    /// Por eso hay que generar el producto cartesiano de ambas listas.
    /// </summary>
    public static class MdlReader
    {
        private const int MinHeaderSize = 220;
        private const int TextureStructSize = 64;

        // Offsets dentro de studiohdr_t
        private const int NumTexturesOffset = 204;
        private const int TextureIndexOffset = 208;
        private const int NumCdTexturesOffset = 212;
        private const int CdTextureIndexOffset = 216;
        private const int NumIncludeModelsOffset = 336;
        private const int IncludeModelIndexOffset = 340;
        private const int AnimBlockNameIndexOffset = 348;
        private const int NumAnimBlocksOffset = 352;
        private const int IncludeModelStructSize = 8;
        private const int MaxIncludeModels = 256;

        // Topes de cordura: un .mdl legitimo no los alcanza, y evitan que un
        // archivo corrupto haga iterar millones de veces.
        private const int MaxTextures = 4096;
        private const int MaxCdTextures = 1024;

        /// <summary>
        /// Otros archivos que el motor carga junto con el modelo: los
        /// <c>$includemodel</c> (tipicamente <c>*_animations.mdl</c>) y el
        /// <c>.ani</c> con las animaciones externas. Sin ellos el modelo carga
        /// sin animar o no carga.
        /// </summary>
        public static IReadOnlyList<string> GetLinkedFiles(byte[] bytes)
        {
            var files = new List<string>();
            if (bytes == null || bytes.Length < NumAnimBlocksOffset + 4) return files;
            if (Encoding.ASCII.GetString(bytes, 0, 4) != "IDST") return files;

            var numIncludes = GameReference.ReadInt32Safe(bytes, NumIncludeModelsOffset);
            var includeIndex = GameReference.ReadInt32Safe(bytes, IncludeModelIndexOffset);
            if (numIncludes > 0 && numIncludes <= MaxIncludeModels && includeIndex > 0)
            {
                for (var i = 0; i < numIncludes.Value; i++)
                {
                    // mstudiomodelgroup_t: szlabelindex, sznameindex, relativos a la struct.
                    var structOffset = includeIndex.Value + i * IncludeModelStructSize;
                    if (structOffset < 0 || structOffset + IncludeModelStructSize > bytes.Length) break;

                    var nameOffset = GameReference.ReadInt32Safe(bytes, structOffset + 4);
                    if (nameOffset == null || nameOffset <= 0) continue;

                    var name = GameReference.ReadNullTerminated(bytes, structOffset + nameOffset.Value);
                    if (!string.IsNullOrWhiteSpace(name)) files.Add(name);
                }
            }

            var numAnimBlocks = GameReference.ReadInt32Safe(bytes, NumAnimBlocksOffset);
            var animBlockName = GameReference.ReadInt32Safe(bytes, AnimBlockNameIndexOffset);
            if (numAnimBlocks > 0 && animBlockName > 0)
            {
                var name = GameReference.ReadNullTerminated(bytes, animBlockName.Value);
                if (!string.IsNullOrWhiteSpace(name)) files.Add(name);
            }

            return files;
        }

        /// <summary>Todas las combinaciones directorio + textura, sin agrupar.</summary>
        public static IReadOnlyList<string> GetMaterialRefs(byte[] bytes)
        {
            var refs = new List<string>();
            foreach (var candidates in GetMaterialCandidates(bytes)) refs.AddRange(candidates);
            return refs;
        }

        /// <summary>
        /// Por cada textura, sus rutas posibles en el orden en que el motor las
        /// prueba. El motor se queda con la primera que existe, asi que exigir
        /// todas reporta como faltantes archivos que nunca iba a buscar.
        /// </summary>
        public static IReadOnlyList<IReadOnlyList<string>> GetMaterialCandidates(byte[] bytes)
        {
            var groups = new List<IReadOnlyList<string>>();
            if (bytes == null || bytes.Length < MinHeaderSize) return groups;

            if (Encoding.ASCII.GetString(bytes, 0, 4) != "IDST") return groups;

            var numTextures = GameReference.ReadInt32Safe(bytes, NumTexturesOffset);
            var textureIndex = GameReference.ReadInt32Safe(bytes, TextureIndexOffset);
            var numCdTextures = GameReference.ReadInt32Safe(bytes, NumCdTexturesOffset);
            var cdTextureIndex = GameReference.ReadInt32Safe(bytes, CdTextureIndexOffset);

            if (numTextures == null || textureIndex == null || numTextures < 0 || numTextures > MaxTextures)
                return groups;

            if (numCdTextures == null || cdTextureIndex == null || numCdTextures < 0 || numCdTextures > MaxCdTextures)
                numCdTextures = 0;

            var textureNames = new List<string>();
            for (var i = 0; i < numTextures.Value; i++)
            {
                var structOffset = textureIndex.Value + (i * TextureStructSize);
                if (structOffset < 0 || structOffset + TextureStructSize > bytes.Length) break;

                var nameOffset = GameReference.ReadInt32Safe(bytes, structOffset);
                if (nameOffset == null) continue;

                // El offset del nombre es relativo al inicio de su propia struct.
                var name = GameReference.ReadNullTerminated(bytes, structOffset + nameOffset.Value);
                if (!string.IsNullOrWhiteSpace(name)) textureNames.Add(name);
            }

            if (textureNames.Count == 0) return groups;

            var textureDirs = new List<string>();
            if (numCdTextures > 0 && cdTextureIndex > 0)
            {
                for (var i = 0; i < numCdTextures.Value; i++)
                {
                    var dirOffset = GameReference.ReadInt32Safe(bytes, cdTextureIndex.Value + (i * 4));
                    if (dirOffset == null) continue;

                    var dir = GameReference.ReadNullTerminated(bytes, dirOffset.Value);
                    if (!string.IsNullOrWhiteSpace(dir)) textureDirs.Add(dir);
                }
            }

            // Sin directorios declarados, el nombre se usa tal cual.
            if (textureDirs.Count == 0) textureDirs.Add(string.Empty);

            foreach (var textureName in textureNames)
            {
                var candidates = new List<string>();
                foreach (var textureDir in textureDirs)
                {
                    var materialPath = GameReference.JoinModelMaterialPath(textureDir, textureName);
                    var reference = GameReference.ToMaterialVmt(materialPath);
                    if (reference != null && !candidates.Contains(reference, StringComparer.OrdinalIgnoreCase))
                        candidates.Add(reference);
                }
                if (candidates.Count > 0) groups.Add(candidates);
            }

            return groups;
        }
    }
}
