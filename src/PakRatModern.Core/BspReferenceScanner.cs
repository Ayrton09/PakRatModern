using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace PakRatModern.Core
{
    /// <summary>
    /// Recolecta todos los archivos que un BSP necesita para cargar bien.
    ///
    /// Se miran tres fuentes distintas porque ninguna sola alcanza: el lump de
    /// entidades (props, skybox, decals), la tabla de texdata (materiales de la
    /// geometria) y el game lump de static props (modelos colocados en el editor,
    /// que no aparecen como entidades).
    /// </summary>
    public static class BspReferenceScanner
    {
        private static readonly Regex KeyValuePattern =
            new Regex("\"([^\"]*)\"\\s*\"([^\"]*)\"", RegexOptions.Compiled);

        private static readonly Regex MaterialKeyPattern =
            new Regex("(texture|decal|overlay|material|sprite)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex FileishPattern =
            new Regex(@"([A-Za-z0-9_\-/\.]+\.(vmt|vtf|mdl|wav|mp3|ogg|pcf|txt|vcd|raw|bik|avi|webm))",
                      RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex SoundValuePattern =
            new Regex(@"\.(wav|mp3|ogg)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>Separadores de las salidas de entidades: coma, o ESC en los juegos nuevos.</summary>
        private static readonly char[] OutputSeparators = { ',', '\x1b' };

        private static readonly char[] SoundPrefixChars = "*#@^)(<>!?$}&~`+%".ToCharArray();

        private static readonly string[] SkyboxSides = { "up", "dn", "lf", "rt", "ft", "bk" };

        private const int MaxGameLumps = 1024;
        private const int MaxStaticPropDictEntries = 10000;
        private const int StaticPropNameLength = 128;
        private const ushort GameLumpCompressed = 0x0001;

        public static HashSet<string> Collect(BspFile bsp, string mapName, bool includeExtras)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            CollectFromEntities(bsp, set);
            CollectStaticProps(bsp, set);
            CollectFromTexData(bsp, set);

            if (includeExtras && !string.IsNullOrWhiteSpace(mapName))
                AddMapExtras(set, mapName);

            return set;
        }

        private static void CollectFromEntities(BspFile bsp, ISet<string> set)
        {
            var entitiesBytes = bsp.GetLumpData(PakLimits.EntitiesLumpIndex);
            if (entitiesBytes.Length == 0) return;

            // Latin-1 y no ASCII: los bytes altos de un nombre no deben volverse '?'.
            var text = ZipInspector.Latin1.GetString(entitiesBytes).Replace('\0', '\n');

            foreach (Match match in KeyValuePattern.Matches(text))
            {
                var key = match.Groups[1].Value.ToLowerInvariant().Trim();
                var value = match.Groups[2].Value.Trim();
                if (string.IsNullOrWhiteSpace(value)) continue;

                switch (key)
                {
                    case "model":
                    case "gibmodel":
                        GameReference.AddModelReference(set, value);
                        break;

                    case "detailmaterial":
                        GameReference.AddMaterialReference(set, value);
                        break;

                    case "skyname":
                        AddSkybox(set, value);
                        break;

                    case "texturename":
                        // env_projectedtexture: una textura, no un material.
                        GameReference.AddTextureReference(set, value);
                        break;

                    case "vscripts":
                        AddVScripts(set, value);
                        break;

                    case "message":
                        // ambient_generic: el sonido completo, que puede tener
                        // espacios o parentesis que el patron general no toma.
                        var sound = value.TrimStart(SoundPrefixChars).Trim();
                        if (SoundValuePattern.IsMatch(sound)) GameReference.AddRef(set, sound);
                        break;

                    default:
                        // Una clave que suene a material y un valor con separador
                        // suele ser una ruta aunque no traiga extension.
                        if (MaterialKeyPattern.IsMatch(key) && (value.Contains("/") || value.Contains("\\")))
                            GameReference.AddMaterialReference(set, value);

                        AddRunScriptFile(set, value);

                        foreach (Match fileMatch in FileishPattern.Matches(value))
                        {
                            var candidate = fileMatch.Groups[1].Value;
                            if (candidate.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase))
                                GameReference.AddModelWithCompanions(set, candidate);
                            else
                                GameReference.AddRef(set, candidate);
                        }
                        break;
                }
            }
        }

        /// <summary>
        /// "vscripts" admite varios scripts separados por espacios, relativos a
        /// scripts/vscripts/ y con .nut implicito (TF2, CS:GO, L4D2, Portal 2).
        /// </summary>
        private static void AddVScripts(ISet<string> set, string value)
        {
            foreach (var script in value.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
            {
                var name = script.Trim('"').Replace('\\', '/').TrimStart('/');
                if (name.Length == 0) continue;

                var dot = name.LastIndexOf('.');
                if (dot < 0 || dot < name.LastIndexOf('/')) name += ".nut";

                if (!name.StartsWith("scripts/vscripts/", StringComparison.OrdinalIgnoreCase))
                    name = "scripts/vscripts/" + name;
                GameReference.AddRef(set, name);
            }
        }

        /// <summary>
        /// Una salida "objetivo,RunScriptFile,script,..." carga un script que
        /// ninguna clave nombra con extension.
        /// </summary>
        private static void AddRunScriptFile(ISet<string> set, string value)
        {
            var parts = value.Split(OutputSeparators);
            if (parts.Length >= 3 && string.Equals(parts[1].Trim(), "RunScriptFile", StringComparison.OrdinalIgnoreCase))
                AddVScripts(set, parts[2]);
        }

        /// <summary>
        /// El skybox son seis caras. Solo se agrega el .vmt de cada una: su
        /// textura sale del propio .vmt, y suponer un .vtf con el mismo nombre
        /// reportaba como faltante un archivo que el material no usa.
        /// </summary>
        private static void AddSkybox(ISet<string> set, string skyName)
        {
            var sky = skyName.Replace('\\', '/').Trim('/');
            if (string.IsNullOrWhiteSpace(sky)) return;

            foreach (var side in SkyboxSides)
                GameReference.AddRef(set, $"materials/skybox/{sky}{side}.vmt");
        }

        private static void CollectFromTexData(BspFile bsp, ISet<string> set)
        {
            var strData = bsp.GetLumpData(PakLimits.TexDataStringDataLumpIndex);
            var strTable = bsp.GetLumpData(PakLimits.TexDataStringTableLumpIndex);
            if (strData.Length == 0 || strTable.Length == 0) return;

            for (var i = 0; i <= strTable.Length - 4; i += 4)
            {
                var offset = BitConverter.ToInt32(strTable, i);
                if (offset < 0 || offset >= strData.Length) continue;

                var material = GameReference.ReadNullTerminated(strData, offset);
                if (string.IsNullOrWhiteSpace(material)) continue;

                var reference = material.EndsWith(".vmt", StringComparison.OrdinalIgnoreCase)
                    ? "materials/" + material
                    : "materials/" + material + ".vmt";

                GameReference.AddRef(set, reference);
            }
        }

        /// <summary>
        /// Los static props viven en el sub-lump 'sprp' del game lump, con un
        /// diccionario de nombres de modelo de 128 bytes cada uno.
        /// </summary>
        private static void CollectStaticProps(BspFile bsp, ISet<string> set)
        {
            var gameLump = bsp.Lumps[PakLimits.GameLumpIndex];
            if (gameLump.FileLen < 4) return;

            var gameEnd = (long)gameLump.FileOfs + gameLump.FileLen;
            if (gameLump.FileOfs < 0 || gameEnd > bsp.Raw.Length) return;

            try
            {
                using (var ms = new MemoryStream(bsp.Raw, gameLump.FileOfs, gameLump.FileLen, false))
                using (var br = new BinaryReader(ms))
                {
                    var lumpCount = br.ReadInt32();
                    if (lumpCount < 0 || lumpCount > MaxGameLumps) return;

                    for (var i = 0; i < lumpCount; i++)
                    {
                        if (ms.Length - ms.Position < 16) return;

                        var id = br.ReadUInt32();
                        var flags = br.ReadUInt16();
                        br.ReadUInt16();            // version
                        var fileOfs = br.ReadInt32();
                        var fileLen = br.ReadInt32();

                        if (id != PakLimits.StaticPropGameLumpId) continue;
                        if (fileOfs < 0 || fileOfs >= bsp.Raw.Length) continue;

                        // En un BSP comprimido cada sub-lump va en LZMA por su
                        // cuenta (flag 1) y su cabecera dice cuanto ocupa.
                        if ((flags & GameLumpCompressed) != 0 &&
                            Lzma.IsSourceCompressed(bsp.Raw, fileOfs, bsp.Raw.Length - fileOfs))
                        {
                            var length = (int)Math.Min(Lzma.SourceBlockLength(bsp.Raw, fileOfs), bsp.Raw.Length - fileOfs);
                            var sprp = Lzma.DecodeSourceBlock(bsp.Raw, fileOfs, length, PakLimits.MaxPakEntryBytes);
                            ReadStaticPropDictionary(sprp, 0, sprp.Length, set);
                            continue;
                        }

                        if (fileLen < 4 || (long)fileOfs + fileLen > bsp.Raw.Length) continue;
                        ReadStaticPropDictionary(bsp.Raw, fileOfs, fileLen, set);
                    }
                }
            }
            catch (Exception)
            {
                // Game lump malformado: se conserva lo recolectado hasta aca.
            }
        }

        private static void ReadStaticPropDictionary(byte[] raw, int offset, int length, ISet<string> set)
        {
            using (var ms = new MemoryStream(raw, offset, length, false))
            using (var br = new BinaryReader(ms))
            {
                var dictCount = br.ReadInt32();
                if (dictCount < 0 || dictCount > MaxStaticPropDictEntries) return;

                for (var i = 0; i < dictCount; i++)
                {
                    if (ms.Length - ms.Position < StaticPropNameLength) break;

                    var nameBytes = br.ReadBytes(StaticPropNameLength);
                    var modelName = GameReference.ReadNullTerminated(nameBytes, 0);
                    GameReference.AddModelReference(set, modelName);
                }
            }
        }

        /// <summary>
        /// Archivos que no estan referenciados dentro del BSP pero que el juego
        /// busca por convencion de nombre: radar, navegacion, overview, el
        /// manifiesto de particulas (sin el, ningun info_particle_system del
        /// mapa encuentra sus efectos), soundscapes y sonidos del nivel.
        /// </summary>
        public static IReadOnlyList<string> MapExtras(string mapName)
        {
            return new[]
            {
                $"maps/{mapName}.nav",
                $"maps/{mapName}.txt",
                $"maps/{mapName}_particles.txt",
                $"maps/{mapName}_level_sounds.txt",
                $"scripts/soundscapes_{mapName}.txt",
                $"resource/overviews/{mapName}.txt",
                $"resource/overviews/{mapName}.dds",
                $"resource/overviews/{mapName}_radar.dds",
                $"materials/overviews/{mapName}.vmt",
                $"materials/overviews/{mapName}.vtf",
                $"materials/overviews/{mapName}_radar.vmt",
                $"materials/overviews/{mapName}_radar.vtf",
            };
        }

        private static void AddMapExtras(ISet<string> set, string mapName)
        {
            foreach (var extra in MapExtras(mapName))
                GameReference.AddRef(set, extra);
        }
    }
}
