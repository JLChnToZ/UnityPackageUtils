using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace JLChnToZ.UnityPackageUtil {
    internal static class MergeFileComparer {
        public static bool AreEqual(string? left, string? right) {
            if (left == null || right == null) return left == right;
            var leftInfo = new FileInfo(left);
            var rightInfo = new FileInfo(right);
            if (!leftInfo.Exists || !rightInfo.Exists) return false;
            if (leftInfo.Length != rightInfo.Length) return false;
            using var leftStream = leftInfo.OpenRead();
            using var rightStream = rightInfo.OpenRead();
            Span<byte> leftBuffer = stackalloc byte[4096];
            Span<byte> rightBuffer = stackalloc byte[4096];
            while (true) {
                int leftRead = leftStream.Read(leftBuffer);
                int rightRead = rightStream.Read(rightBuffer);
                if (leftRead != rightRead || !SpansEqual(leftBuffer[..leftRead], rightBuffer[..rightRead]))
                    return false;
                if (leftRead == 0) return true;
            }
        }

        private static bool SpansEqual(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right) {
            if (left.Length != right.Length) return false;
            for (int i = 0; i < left.Length; i++)
                if (left[i] != right[i]) return false;
            return true;
        }

        public static string? Hash(string path) {
            if (!File.Exists(path)) return null;
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream));
        }

        public static string? Fingerprint(string path) {
            if (Directory.Exists(path)) return "directory";
            return Hash(path);
        }

        public static bool IsLikelyText(string path) {
            using var stream = File.OpenRead(path);
            Span<byte> buffer = stackalloc byte[(int)Math.Min(4096, stream.Length)];
            int count = stream.Read(buffer);
            if (count == 0) return true;
            int control = 0;
            foreach (byte value in buffer[..count]) {
                switch (value) {
                    case 0:
                        return false;
                    case < 9:
                    case > 13 and < 32:
                        control++;
                        break;
                }
            }
            return control <= count / 100;
        }

        public static bool IsUnityYaml(string path) {
            if (!IsLikelyText(path)) return false;
            using var stream = File.OpenRead(path);
            using var reader = new StreamReader(stream, Encoding.UTF8, true, 1024, true);
            string firstLine = reader.ReadLine() ?? string.Empty;
            if (firstLine.StartsWith("%YAML", StringComparison.Ordinal) ||
                firstLine.StartsWith("fileFormatVersion:", StringComparison.Ordinal))
                return true;
            string extension = Path.GetExtension(path);
            return extension.Equals(".unity", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".prefab", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".asset", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".meta", StringComparison.OrdinalIgnoreCase);
        }
    }
}
