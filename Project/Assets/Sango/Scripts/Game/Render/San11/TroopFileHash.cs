using System;
using System.Security.Cryptography;

namespace Sango.Render
{
    internal static class TroopFileHash
    {
        internal static string Digest(byte[] data)
        {
            using var algorithm=SHA256.Create();
            return Convert.ToBase64String(algorithm.ComputeHash(data));
        }
    }
}
