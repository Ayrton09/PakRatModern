using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using PakRatModern.Core;

namespace PakRatModern.Tests
{
    /// <summary>
    /// Casos donde el GUI y la CLI aceptaban o escribian cosas distintas, y
    /// referencias que el scan no seguia.
    /// </summary>
    internal static class ParityAndScanTests
    {
        public static void Run(Action<bool, string> check)
        {
            TestEntryCountIsNotTrusted(check);
            TestLocalNameMustMatch(check);
            TestLimitsCoverSkippedEntries(check);
            TestAsciiOnlyCaseFolding(check);
            TestReplaceKeepsExistingName(check);
            TestFailedSaveKeepsDocumentInSync(check);
            TestInternalPathWhitespace(check);
            TestMaterialPathUnderNestedRoot(check);
            TestVmtOnOneLine(check);
            TestEntityScriptsAndSounds(check);
            TestIncludedModelsAndAni(check);
            TestGamePathWithTrailingSlash(check);
            TestBadGameInfoPathDoesNotAbortScan(check);
        }

        private static byte[] Pak(params (string Name, string Content)[] files)
        {
            var entries = PakArchive.NewEntryMap();
            foreach (var (name, content) in files)
                entries[name] = new PakEntry(name, Encoding.ASCII.GetBytes(content));
            return PakArchive.Write(entries);
        }

        /// <summary>Con un EOCD que declaraba menos entradas, el GUI perdia las demas al guardar.</summary>
        private static void TestEntryCountIsNotTrusted(Action<bool, string> check)
        {
            var zip = Pak(("a/one.txt", "1"), ("a/two.txt", "2"));
            var eocd = zip.Length - 22;
            BitConverter.GetBytes((ushort)1).CopyTo(zip, eocd + 8);
            BitConverter.GetBytes((ushort)1).CopyTo(zip, eocd + 10);

            var entries = PakArchive.Read(zip);
            check(entries.Count == 2, $"zip: con el EOCD diciendo 1 entrada se leyeron {entries.Count} de 2");
        }

        private static void TestLocalNameMustMatch(Action<bool, string> check)
        {
            var zip = Pak(("a/one.txt", "1"), ("a/two.txt", "2"));
            var local = IndexOf(zip, Encoding.ASCII.GetBytes("a/two.txt"));
            zip[local] = (byte)'b';

            string message = null;
            try { PakArchive.Read(zip); }
            catch (InvalidDataException ex) { message = ex.Message; }
            check(message != null && message.Contains("local header"),
                $"zip: acepto una cabecera local con otro nombre -> {message ?? "sin error"}");
        }

        /// <summary>Como la CLI: los limites cuentan tambien las entradas que se descartan por su nombre.</summary>
        private static void TestLimitsCoverSkippedEntries(Action<bool, string> check)
        {
            var zip = Pak(("ok.txt", "1"), ("CON/abs.txt", "2"));
            var central = IndexOf(zip, new byte[] { 0x50, 0x4b, 0x01, 0x02 });
            // La segunda entrada del directorio central es CON/abs.txt (orden ordinal).
            var second = central + 46 + "CON/abs.txt".Length;
            if (BitConverter.ToUInt32(zip, second) != 0x02014b50) second = central;
            BitConverter.GetBytes(600u * 1024 * 1024).CopyTo(zip, second + 24);

            var refused = false;
            try { PakArchive.Read(zip); }
            catch (InvalidDataException ex) { refused = ex.Message.Contains("too large"); }
            check(refused, "limites: una entrada descartada de 600 MB no se rechazo como en la CLI");
        }

        private static void TestAsciiOnlyCaseFolding(Action<bool, string> check)
        {
            var map = PakArchive.NewEntryMap();
            map["materials/k.vmt"] = new PakEntry("materials/k.vmt", new byte[] { 1 });
            map["materials/K.vmt"] = new PakEntry("materials/K.vmt", new byte[] { 2 });
            map["materials/\u212a.vmt"] = new PakEntry("materials/\u212a.vmt", new byte[] { 3 });
            check(map.Count == 2, $"mayusculas: el signo Kelvin y la k deberian ser entradas distintas, como en el motor (hay {map.Count})");
        }

        private static void TestReplaceKeepsExistingName(Action<bool, string> check)
        {
            var temp = NewTemp("pakrat_case_");
            try
            {
                var path = Path.Combine(temp, "m.bsp");
                File.WriteAllBytes(path, SyntheticBsp.Build(pak: Pak(("materials/Custom/A.vmt", "old"))).Raw);
                var doc = PakDocument.Open(path);
                doc.AddOrReplace("materials/custom/a.vmt", Encoding.ASCII.GetBytes("new"));
                var entry = doc.Entries.Values.Single();
                check(entry.FullPath == "materials/Custom/A.vmt" && Encoding.ASCII.GetString(entry.Data) == "new",
                    $"reemplazo: cambio el nombre a {entry.FullPath}; la CLI conserva el que estaba");
            }
            finally { TryDelete(temp); }
        }

        /// <summary>Un guardado fallido dejaba el BSP en memoria distinto del disco.</summary>
        private static void TestFailedSaveKeepsDocumentInSync(Action<bool, string> check)
        {
            var temp = NewTemp("pakrat_fail_");
            try
            {
                var path = Path.Combine(temp, "m.bsp");
                File.WriteAllBytes(path, SyntheticBsp.Build(pak: Pak(("a.txt", "1"))).Raw);
                var doc = PakDocument.Open(path);
                var before = (byte[])doc.Bsp.Raw.Clone();
                doc.AddOrReplace("b.txt", Encoding.ASCII.GetBytes("2"));

                var failed = false;
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    try { doc.Save(path, createBackup: false); }
                    catch (IOException) { failed = true; }
                    catch (UnauthorizedAccessException) { failed = true; }
                }

                check(failed, "guardado fallido: el archivo bloqueado no hizo fallar el guardado");
                check(doc.Bsp.Raw.SequenceEqual(before), "guardado fallido: el BSP en memoria quedo con el PAK nuevo");
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
                check(!doc.HasChangedOnDisk(), "guardado fallido: un archivo solo tocado se tomo como cambiado");
            }
            finally { TryDelete(temp); }
        }

        /// <summary>La misma regla que la CLI: solo se quitan espacios.</summary>
        private static void TestInternalPathWhitespace(Action<bool, string> check)
        {
            bool Refused(string p)
            {
                try { ArchivePath.Normalize(p); return false; }
                catch (ArgumentException) { return true; }
            }

            check(Refused("\x1fmaterials/a.vmt"), "rutas: acepto un caracter de control al principio");
            check(Refused("materials/a.vmt\x1c"), "rutas: acepto un caracter de control al final");
            check(!Refused("materials/\u00a0/a.vmt"), "rutas: rechazo una carpeta con espacio no ASCII, que la CLI acepta");
            check(ArchivePath.Normalize(" materials/a.vmt ") == "materials/a.vmt", "rutas: no quito los espacios de los extremos");
            check(ArchivePath.Normalize("materials/b.vmt\u00a0") == "materials/b.vmt\u00a0",
                "rutas: cambio un nombre que termina en espacio no ASCII");
        }

        private static void TestMaterialPathUnderNestedRoot(Action<bool, string> check)
        {
            var game = Path.Combine(Path.GetTempPath(), "no_such_game_root");
            string Packed(string disk) => ArchivePath.FromDiskPath(disk, game);

            check(Packed(@"C:\work\materials\vgui\maps\menu_thumb_x.vmt") == "materials/vgui/maps/menu_thumb_x.vmt",
                "rutas: materials/vgui/maps se empaqueto como maps/");
            check(Packed(@"C:\work\materials\maps\mymap\models\x.vtf") == "materials/maps/mymap/models/x.vtf",
                "rutas: materials/maps/<mapa>/models se empaqueto como models/");
            check(Packed(@"C:\Users\me\Documents\maps\mymap\materials\wall.vmt") == "materials/wall.vmt",
                "rutas: una carpeta del usuario llamada maps volvio a quedar dentro del mapa");
            check(Packed(@"C:\Users\me\Documents\maps\mymap\models\crate.mdl") == "models/crate.mdl",
                "rutas: cambio la deduccion de los modelos");
        }

        private static void TestVmtOnOneLine(Action<bool, string> check)
        {
            var refs = VmtParser.GetDependencies(
                "UnlitGeneric { $basetexture \"a/one\" \"$bumpmap\" \"a/two\" $detail a/three [$X360] $envmapmask a/four }\n" +
                "patch { include \"materials/a/base.vmt\" insert { $selfillummask \"a/five\" } }\n" +
                "\"Water\" { \"$underwateroverlay\" \"effects/warp\" // comentario \"$basetexture\" \"no/esto\"\n" +
                "\"$fallbackmaterial\" \"nature/wfb\" }\n").ToList();

            foreach (var expected in new[]
            {
                "materials/a/one.vtf", "materials/a/two.vtf", "materials/a/three.vtf", "materials/a/four.vtf",
                "materials/a/five.vtf", "materials/a/base.vmt", "materials/effects/warp.vmt", "materials/nature/wfb.vmt",
            })
            {
                check(refs.Contains(expected), $"vmt en una linea: falta {expected}");
            }

            check(!refs.Contains("materials/no/esto.vtf"), "vmt: leyo un parametro comentado");
            check(!refs.Contains("materials/effects/warp.vtf"), "vmt: $underwateroverlay es un material, no una textura");
        }

        private static void TestEntityScriptsAndSounds(Action<bool, string> check)
        {
            var temp = NewTemp("pakrat_ent_");
            var game = Path.Combine(temp, "cstrike");
            try
            {
                Write(game, "scripts/vscripts/myscript.nut", "x");
                Write(game, "sound/ambient/my sound (1).wav", "x");
                Write(game, "sound/ambient/wind.ogg", "x");
                Write(game, "scripts/soundscapes_de_s.txt", "\"s\" { \"playlooping\" { \"wave\" \"ambient/wind.ogg\" } }\n");

                var entities =
                    "{\n\"classname\" \"logic_relay\"\n\"OnTrigger\" \"s,RunScriptFile,myscript,0,-1\"\n}\n" +
                    "{\n\"classname\" \"ambient_generic\"\n\"message\" \"#ambient/my sound (1).wav\"\n}\n";
                var bsp = SyntheticBsp.Build(entities: Encoding.ASCII.GetBytes(entities));
                var rows = new ScanService(PakArchive.NewEntryMap(), game).Scan(bsp, "de_s", includeExtras: true).Rows;
                ScanRow Row(string p) => rows.FirstOrDefault(r => string.Equals(r.Path, p, StringComparison.OrdinalIgnoreCase));

                check(Row("scripts/vscripts/myscript.nut")?.Status == ScanStatus.CanAdd, "scan: no siguio RunScriptFile");
                check(Row("sound/ambient/my sound (1).wav")?.Status == ScanStatus.CanAdd, "scan: no tomo un sonido con espacios");
                check(Row("sound/ambient/wind.ogg")?.Status == ScanStatus.CanAdd, "scan: el .ogg del soundscape quedo sin sound/");
            }
            finally { TryDelete(temp); }
        }

        private static void TestIncludedModelsAndAni(Action<bool, string> check)
        {
            var temp = NewTemp("pakrat_inc_");
            var game = Path.Combine(temp, "cstrike");
            try
            {
                Write(game, "models/m/guy.mdl", Mdl(includes: new[] { "models/m/guy_animations.mdl" }, ani: "models/m/guy.ani"));
                Write(game, "models/m/guy.vvd", "x");
                Write(game, "models/m/guy.ani", "x");
                Write(game, "models/m/guy_animations.mdl", Mdl(textures: new[] { "anim_tex" }, cdDir: "models/m/"));
                Write(game, "materials/models/m/anim_tex.vmt", "\"VertexLitGeneric\" { }");

                var bsp = SyntheticBsp.Build(entities: Encoding.ASCII.GetBytes("{\n\"model\" \"models/m/guy.mdl\"\n}\n"));
                var rows = new ScanService(PakArchive.NewEntryMap(), game).Scan(bsp, "x", includeExtras: false).Rows;
                ScanRow Row(string p) => rows.FirstOrDefault(r => string.Equals(r.Path, p, StringComparison.OrdinalIgnoreCase));

                check(Row("models/m/guy_animations.mdl")?.Status == ScanStatus.CanAdd, "mdl: no siguio $includemodel");
                check(Row("models/m/guy.ani")?.Status == ScanStatus.CanAdd, "mdl: no pidio el .ani");
                check(Row("materials/models/m/anim_tex.vmt")?.Status == ScanStatus.CanAdd,
                    "mdl: no siguio los materiales del modelo incluido");
            }
            finally { TryDelete(temp); }
        }

        /// <summary>Con "...\tf\" los VPK de |all_source_engine_paths| se buscaban dentro de tf.</summary>
        private static void TestGamePathWithTrailingSlash(Action<bool, string> check)
        {
            var temp = NewTemp("pakrat_slash_");
            var game = Path.Combine(temp, "tf");
            try
            {
                Write(game, "gameinfo.txt",
                    "\"GameInfo\"\n{\n\tFileSystem\n\t{\n\t\tSearchPaths\n\t\t{\n" +
                    "\t\t\tgame |all_source_engine_paths|hl2/hl2_misc.vpk\n\t\t\tgame |gameinfo_path|.\n\t\t}\n\t}\n}\n");
                Directory.CreateDirectory(Path.Combine(temp, "hl2"));
                ScanServiceTests.WriteVpk(Path.Combine(temp, "hl2", "hl2_misc_dir.vpk"), ("vmt", "materials/stock", "wall"));

                var bsp = SyntheticBsp.Build(
                    texDataStringData: Encoding.ASCII.GetBytes("stock/wall\0"),
                    texDataStringTable: BitConverter.GetBytes(0));

                foreach (var root in new[] { game, game + Path.DirectorySeparatorChar, game + "/" })
                {
                    var rows = new ScanService(PakArchive.NewEntryMap(), root).Scan(bsp, "x", includeExtras: false).Rows;
                    var row = rows.FirstOrDefault(r => r.Path == "materials/stock/wall.vmt");
                    check(row?.Status == ScanStatus.BaseGameVpk, $"gameinfo: con el Game Path \"{root}\" no encontro el VPK del motor");
                }
            }
            finally { TryDelete(temp); }
        }

        private static void TestBadGameInfoPathDoesNotAbortScan(Action<bool, string> check)
        {
            var temp = NewTemp("pakrat_badgi_");
            var game = Path.Combine(temp, "cstrike");
            try
            {
                Write(game, "gameinfo.txt",
                    "\"GameInfo\"\n{\n\tFileSystem\n\t{\n\t\tSearchPaths\n\t\t{\n" +
                    "\t\t\tGame \"bad|path\"\n\t\t\tGame |gameinfo_path|.\n\t\t}\n\t}\n}\n");
                Write(game, "materials/a.vmt", "\"LightmappedGeneric\" { }");
                var bsp = SyntheticBsp.Build(
                    texDataStringData: Encoding.ASCII.GetBytes("a\0"),
                    texDataStringTable: BitConverter.GetBytes(0));

                ScanResult result = null;
                try { result = new ScanService(PakArchive.NewEntryMap(), game).Scan(bsp, "x", includeExtras: false); }
                catch (Exception ex) { check(false, $"gameinfo: una ruta invalida aborto el scan -> {ex.Message}"); return; }
                check(result.Rows.Any(r => r.Path == "materials/a.vmt" && r.Status == ScanStatus.CanAdd),
                    "gameinfo: con una ruta invalida no encontro los demas archivos");
            }
            finally { TryDelete(temp); }
        }

        /// <summary>studiohdr_t minimo con texturas, $includemodel y .ani.</summary>
        private static byte[] Mdl(string[] textures = null, string cdDir = null, string[] includes = null, string ani = null)
        {
            textures = textures ?? new string[0];
            includes = includes ?? new string[0];

            var raw = new List<byte>(new byte[408]);
            void Int(int offset, int value) { var b = BitConverter.GetBytes(value); for (var i = 0; i < 4; i++) raw[offset + i] = b[i]; }
            int Str(string s) { var at = raw.Count; raw.AddRange(Encoding.ASCII.GetBytes(s)); raw.Add(0); return at; }

            Encoding.ASCII.GetBytes("IDST").Select((b, i) => (b, i)).ToList().ForEach(t => raw[t.i] = t.b);
            Int(4, 48);

            var textureIndex = raw.Count;
            raw.AddRange(new byte[64 * textures.Length]);
            var cdIndex = raw.Count;
            if (cdDir != null) raw.AddRange(new byte[4]);
            var includeIndex = raw.Count;
            raw.AddRange(new byte[8 * includes.Length]);

            for (var i = 0; i < textures.Length; i++)
            {
                var structAt = textureIndex + 64 * i;
                Int(structAt, Str(textures[i]) - structAt);
            }
            if (cdDir != null) Int(cdIndex, Str(cdDir));
            for (var i = 0; i < includes.Length; i++)
            {
                var structAt = includeIndex + 8 * i;
                Int(structAt + 4, Str(includes[i]) - structAt);
            }

            Int(204, textures.Length);
            Int(208, textureIndex);
            Int(212, cdDir != null ? 1 : 0);
            Int(216, cdIndex);
            Int(336, includes.Length);
            Int(340, includeIndex);
            if (ani != null)
            {
                Int(348, Str(ani));
                Int(352, 1);
            }
            return raw.ToArray();
        }

        private static int IndexOf(byte[] haystack, byte[] needle)
        {
            for (var i = 0; i <= haystack.Length - needle.Length; i++)
            {
                var j = 0;
                while (j < needle.Length && haystack[i + j] == needle[j]) j++;
                if (j == needle.Length) return i;
            }
            return -1;
        }

        private static void Write(string root, string relative, string content) =>
            Write(root, relative, Encoding.ASCII.GetBytes(content));

        private static void Write(string root, string relative, byte[] content)
        {
            var path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, content);
        }

        private static string NewTemp(string prefix)
        {
            var path = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        private static void TryDelete(string path)
        {
            try { Directory.Delete(path, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
