using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEngine;

namespace CarExpert.Saving
{
    /// <summary>Reading and writing the file of a saved game: named pieces, each packed on its own with a checksum.</summary>
    internal static class SaveIO
    {
        private const uint Mark = 0x42505845; // "EXPB"
        private const int Version = 1;

        public static void Write(this BinaryWriter w, Vector3 v) { w.Write(v.x); w.Write(v.y); w.Write(v.z); }
        public static void Write(this BinaryWriter w, Quaternion q) { w.Write(q.x); w.Write(q.y); w.Write(q.z); w.Write(q.w); }
        public static Vector3 ReadVector3(this BinaryReader r) => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        public static Quaternion ReadQuaternion(this BinaryReader r) => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());

        public static byte[] Pack(byte[] raw)
        {
            using var to = new MemoryStream();
            using (var z = new DeflateStream(to, System.IO.Compression.CompressionLevel.Fastest, true)) z.Write(raw, 0, raw.Length);
            return to.ToArray();
        }

        public static byte[] Unpack(byte[] packed, int length)
        {
            var raw = new byte[length];
            using var z = new DeflateStream(new MemoryStream(packed), CompressionMode.Decompress);
            for (int at = 0; at < length;)
            {
                int n = z.Read(raw, at, length - at);
                if (n <= 0) throw new EndOfStreamException();
                at += n;
            }
            return raw;
        }

        private static uint Sum(byte[] data)
        {
            uint a = 1, b = 0;
            foreach (byte x in data) { a = (a + x) % 65521; b = (b + a) % 65521; }
            return b << 16 | a;
        }

        public struct Piece { public byte[] Packed; public int Length; }

        /// <summary>Written next to the old file first, so a crash halfway never leaves a broken one.</summary>
        public static void WriteFile(string path, Dictionary<string, Piece> pieces)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string half = path + ".new";
            using (var f = new BinaryWriter(File.Create(half)))
            {
                f.Write(Mark);
                f.Write(Version);
                f.Write(pieces.Count);
                foreach (var (name, p) in pieces)
                {
                    f.Write(name);
                    f.Write(p.Length);
                    f.Write(p.Packed.Length);
                    f.Write(Sum(p.Packed));
                    f.Write(p.Packed);
                }
            }
            if (File.Exists(path)) File.Replace(half, path, null);
            else File.Move(half, path);
        }

        /// <summary>Null if there is no such file. Throws if it is damaged.</summary>
        public static Dictionary<string, Piece> ReadFile(string path)
        {
            if (!File.Exists(path)) return null;
            using var f = new BinaryReader(File.OpenRead(path));
            if (f.ReadUInt32() != Mark) throw new InvalidDataException("not a saved game");
            int version = f.ReadInt32();
            if (version != Version) throw new InvalidDataException($"made by another version of the game ({version})");
            var pieces = new Dictionary<string, Piece>();
            int n = f.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                string name = f.ReadString();
                int length = f.ReadInt32(), packed = f.ReadInt32();
                uint sum = f.ReadUInt32();
                var data = f.ReadBytes(packed);
                if (data.Length != packed || Sum(data) != sum) throw new InvalidDataException($"'{name}' is damaged");
                pieces[name] = new Piece { Packed = data, Length = length };
            }
            return pieces;
        }
    }
}
