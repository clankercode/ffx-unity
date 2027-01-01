// FFXU (lane opt-tests-cloth-and-other): whether two long arrays hold the same.
#nullable enable
using System;
using System.Runtime.InteropServices;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>
    /// <c>Assert.That(got, Is.EqualTo(want))</c> for long arrays. NUnit walks an array an object at a time (a picture of
    /// 200,000 pixels took a second, a body of a megabyte half of one), so the memory is compared first and NUnit is asked
    /// only when it differs: for its verdict, and its words on where.
    /// </summary>
    internal static class Same
    {
        internal static void Items<T>(T[]? got, T[]? want, string what = "") where T : unmanaged
        {
            if (got != null && want != null && got.Length == want.Length
                && MemoryMarshal.AsBytes(got.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(want.AsSpan()))) return;
            Assert.That(got, Is.EqualTo(want), what);
        }
    }
}
