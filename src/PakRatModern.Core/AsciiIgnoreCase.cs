using System;
using System.Collections.Generic;

namespace PakRatModern.Core
{
    /// <summary>
    /// Compara rutas ignorando mayusculas solo en A-Z, como el motor
    /// (V_stricmp) y la CLI. OrdinalIgnoreCase junta tambien letras no ASCII
    /// que el motor distingue, y las dos herramientas unificaban entradas
    /// distintas.
    /// </summary>
    public sealed class AsciiIgnoreCase : IEqualityComparer<string>, IComparer<string>
    {
        public static readonly AsciiIgnoreCase Instance = new AsciiIgnoreCase();

        private AsciiIgnoreCase()
        {
        }

        public static bool Same(string a, string b) => Instance.Equals(a, b);

        public bool Equals(string x, string y)
        {
            if (ReferenceEquals(x, y)) return true;
            if (x == null || y == null || x.Length != y.Length) return false;

            for (var i = 0; i < x.Length; i++)
            {
                if (Fold(x[i]) != Fold(y[i])) return false;
            }
            return true;
        }

        public int GetHashCode(string value)
        {
            if (value == null) return 0;

            unchecked
            {
                var hash = (int)2166136261;
                foreach (var c in value)
                    hash = (hash ^ Fold(c)) * 16777619;
                return hash;
            }
        }

        public int Compare(string x, string y)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x == null) return -1;
            if (y == null) return 1;

            var length = Math.Min(x.Length, y.Length);
            for (var i = 0; i < length; i++)
            {
                var diff = Fold(x[i]) - Fold(y[i]);
                if (diff != 0) return diff;
            }
            return x.Length - y.Length;
        }

        private static char Fold(char c) => c >= 'A' && c <= 'Z' ? (char)(c + 32) : c;
    }
}
