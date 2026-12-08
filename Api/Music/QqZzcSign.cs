using System;
using System.Security.Cryptography;
using System.Text;

namespace MusicLyricApp.Api.Music
{
    /// <summary>
    /// zzc request signature for QQ Music's signed channel
    /// (POST u.y.qq.com/cgi-bin/musics.fcg?sign=zzc...). Pure SHA1/index-pick/XOR/base64;
    /// the scheme the web client has used since 2024-07 and lx-music ships. Spec + test
    /// vectors: docs/qq-research-community-2026-11-08.md.
    /// </summary>
    public static class QqZzcSign
    {
        private static readonly int[] Part1Indexes = { 23, 14, 6, 36, 16, 7, 19 };
        private static readonly int[] Part2Indexes = { 16, 1, 32, 12, 19, 27, 8, 5 };

        private static readonly byte[] ScrambleValues =
        {
            89, 39, 179, 150, 218, 82, 58, 252, 177, 52, 186, 123,
            120, 64, 242, 133, 143, 161, 121, 179
        };

        /// <summary>
        /// Signs the exact request body string. The signature covers the bytes as sent,
        /// so callers must sign the same string they transmit (field order and whitespace
        /// included).
        /// </summary>
        public static string Sign(string payload)
        {
            if (payload == null) throw new ArgumentNullException(nameof(payload));

            string hashHex;
            using (var sha1 = SHA1.Create())
            {
                var digest = sha1.ComputeHash(Encoding.UTF8.GetBytes(payload));
                var sb = new StringBuilder(digest.Length * 2);
                foreach (var b in digest)
                {
                    sb.Append(b.ToString("X2"));
                }
                hashHex = sb.ToString(); // 40 uppercase hex chars
            }

            var part1 = new StringBuilder(Part1Indexes.Length);
            foreach (var i in Part1Indexes)
            {
                part1.Append(hashHex[i]);
            }

            var part2 = new StringBuilder(Part2Indexes.Length);
            foreach (var i in Part2Indexes)
            {
                part2.Append(hashHex[i]);
            }

            var scrambled = new byte[ScrambleValues.Length];
            for (var i = 0; i < ScrambleValues.Length; i++)
            {
                scrambled[i] = (byte)(ScrambleValues[i] ^ Convert.ToByte(hashHex.Substring(i * 2, 2), 16));
            }

            var body = Convert.ToBase64String(scrambled);
            var trimmed = new StringBuilder(body.Length);
            foreach (var c in body)
            {
                if (c != '/' && c != '+' && c != '=' && c != '\\')
                {
                    trimmed.Append(c);
                }
            }

            return ("zzc" + part1 + trimmed + part2).ToLowerInvariant();
        }
    }
}
