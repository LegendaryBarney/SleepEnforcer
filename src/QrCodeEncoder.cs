using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text;

namespace SleepEnforcer
{
    public sealed class QrMatrix
    {
        public int Version { get; private set; }
        public int Size { get; private set; }
        public int MaskPattern { get; private set; }
        public bool[,] Modules { get; private set; }

        public QrMatrix(int version, int size, int maskPattern, bool[,] modules)
        {
            Version = version;
            Size = size;
            MaskPattern = maskPattern;
            Modules = modules;
        }

        public bool GetModule(int row, int col)
        {
            return Modules[row, col];
        }

        public Bitmap RenderToBitmap(int modulePixels, int quietZoneModules)
        {
            if (modulePixels < 1) throw new ArgumentOutOfRangeException("modulePixels");
            if (quietZoneModules < 0) throw new ArgumentOutOfRangeException("quietZoneModules");

            int totalModules = Size + quietZoneModules * 2;
            int width = totalModules * modulePixels;
            int height = totalModules * modulePixels;
            Bitmap bmp = new Bitmap(width, height, PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                for (int r = 0; r < Size; r++)
                {
                    int py = (r + quietZoneModules) * modulePixels;
                    for (int c = 0; c < Size; c++)
                    {
                        if (Modules[r, c])
                        {
                            int px = (c + quietZoneModules) * modulePixels;
                            g.FillRectangle(Brushes.Black, px, py, modulePixels, modulePixels);
                        }
                    }
                }
            }
            return bmp;
        }
    }

    /// <summary>
    /// Pure C# QR Code encoder supporting Byte mode, Error Correction Level M, Versions 1..10.
    /// Zero third-party dependencies.
    /// </summary>
    public static class QrCodeEncoder
    {
        private sealed class VersionSpec
        {
            public readonly int Version;
            public readonly int DataCodewords;
            public readonly int EcCodewordsPerBlock;
            public readonly int Group1Blocks;
            public readonly int Group1DataCodewords;
            public readonly int Group2Blocks;
            public readonly int Group2DataCodewords;
            public readonly int RemainderBits;
            public readonly int[] AlignmentCenters;

            public VersionSpec(
                int version,
                int dataCodewords,
                int ecPerBlock,
                int g1Blocks,
                int g1Data,
                int g2Blocks,
                int g2Data,
                int remainderBits,
                int[] alignmentCenters)
            {
                Version = version;
                DataCodewords = dataCodewords;
                EcCodewordsPerBlock = ecPerBlock;
                Group1Blocks = g1Blocks;
                Group1DataCodewords = g1Data;
                Group2Blocks = g2Blocks;
                Group2DataCodewords = g2Data;
                RemainderBits = remainderBits;
                AlignmentCenters = alignmentCenters;
            }

            public int MaxByteCapacity
            {
                get
                {
                    int headerBits = Version >= 10 ? 20 : 12;
                    return (DataCodewords * 8 - headerBits) / 8;
                }
            }
        }

        // ISO/IEC 18004 EC Level M tables for Versions 1..10
        private static readonly VersionSpec[] VersionSpecs = new VersionSpec[]
        {
            new VersionSpec(1,  16,  10, 1, 16, 0,  0, 0, new int[0]),
            new VersionSpec(2,  28,  16, 1, 28, 0,  0, 7, new int[] { 6, 18 }),
            new VersionSpec(3,  44,  26, 1, 44, 0,  0, 7, new int[] { 6, 22 }),
            new VersionSpec(4,  64,  18, 2, 32, 0,  0, 7, new int[] { 6, 26 }),
            new VersionSpec(5,  86,  24, 2, 43, 0,  0, 7, new int[] { 6, 30 }),
            new VersionSpec(6,  108, 16, 4, 27, 0,  0, 7, new int[] { 6, 34 }),
            new VersionSpec(7,  124, 18, 4, 31, 0,  0, 0, new int[] { 6, 22, 38 }),
            new VersionSpec(8,  154, 22, 2, 38, 2, 39, 0, new int[] { 6, 24, 42 }),
            new VersionSpec(9,  182, 22, 3, 36, 2, 37, 0, new int[] { 6, 26, 46 }),
            new VersionSpec(10, 216, 26, 4, 43, 1, 44, 0, new int[] { 6, 28, 50 })
        };

        private static readonly int[] GfExp = new int[512];
        private static readonly int[] GfLog = new int[256];

        static QrCodeEncoder()
        {
            int x = 1;
            for (int i = 0; i < 255; i++)
            {
                GfExp[i] = x;
                GfLog[x] = i;
                x <<= 1;
                if ((x & 0x100) != 0)
                {
                    x ^= 0x11D;
                }
            }
            for (int i = 255; i < 512; i++)
            {
                GfExp[i] = GfExp[i - 255];
            }
        }

        public static QrMatrix Encode(string text)
        {
            if (text == null) throw new ArgumentNullException("text");
            byte[] utf8 = Encoding.UTF8.GetBytes(text);
            return EncodeBytes(utf8);
        }

        public static QrMatrix EncodeBytes(byte[] data)
        {
            if (data == null) throw new ArgumentNullException("data");
            VersionSpec spec = SelectVersion(data.Length);
            byte[] dataCodewords = BuildDataCodewords(data, spec);
            byte[] finalStream = BuildErrorCorrectedStream(dataCodewords, spec);

            int size = 17 + spec.Version * 4;
            bool[,] baseModules = new bool[size, size];
            bool[,] isFunction = new bool[size, size];

            PlaceFunctionPatterns(baseModules, isFunction, spec, size);
            PlaceDataBits(baseModules, isFunction, finalStream, spec.RemainderBits, size);

            int bestMask = 0;
            int bestPenalty = int.MaxValue;
            bool[,] bestMatrix = null;

            for (int mask = 0; mask < 8; mask++)
            {
                bool[,] candidate = (bool[,])baseModules.Clone();
                ApplyMask(candidate, isFunction, mask, size);
                WriteFormatInformation(candidate, mask, size);
                if (spec.Version >= 7)
                {
                    WriteVersionInformation(candidate, spec.Version, size);
                }
                int penalty = CalculatePenalty(candidate, size);
                if (penalty < bestPenalty)
                {
                    bestPenalty = penalty;
                    bestMask = mask;
                    bestMatrix = candidate;
                }
            }

            return new QrMatrix(spec.Version, size, bestMask, bestMatrix);
        }

        public static Bitmap RenderBitmap(string text, int modulePixels, int quietZoneModules)
        {
            QrMatrix matrix = Encode(text);
            return matrix.RenderToBitmap(modulePixels, quietZoneModules);
        }

        public static int ComputeFormatBits(int maskPattern)
        {
            // EC Level M = 00 (binary)
            int data = (0x00 << 3) | (maskPattern & 0x07);
            int rem = data << 10;
            for (int i = 14; i >= 10; i--)
            {
                if (((rem >> i) & 1) != 0)
                {
                    rem ^= 0x537 << (i - 10);
                }
            }
            return ((data << 10) | rem) ^ 0x5412;
        }

        public static int ComputeVersionBits(int version)
        {
            int rem = version << 12;
            for (int i = 17; i >= 12; i--)
            {
                if (((rem >> i) & 1) != 0)
                {
                    rem ^= 0x1F25 << (i - 12);
                }
            }
            return (version << 12) | rem;
        }

        internal static byte[] ComputeReedSolomonRemainder(byte[] data, int ecLen)
        {
            byte[] gen = BuildGeneratorPolynomial(ecLen);
            byte[] rem = new byte[ecLen];
            for (int i = 0; i < data.Length; i++)
            {
                int factor = data[i] ^ rem[0];
                Array.Copy(rem, 1, rem, 0, ecLen - 1);
                rem[ecLen - 1] = 0;
                if (factor != 0)
                {
                    for (int j = 0; j < ecLen; j++)
                    {
                        rem[j] ^= (byte)GfMul(gen[j + 1], factor);
                    }
                }
            }
            return rem;
        }

        internal static bool VerifyReedSolomonBlock(byte[] data, byte[] ec)
        {
            // Evaluate polynomial (data || ec) at alpha^0 .. alpha^(ec.Length-1); all syndromes must be 0.
            for (int i = 0; i < ec.Length; i++)
            {
                int root = GfExp[i];
                int acc = 0;
                for (int j = 0; j < data.Length; j++)
                {
                    acc = GfMul(acc, root) ^ data[j];
                }
                for (int j = 0; j < ec.Length; j++)
                {
                    acc = GfMul(acc, root) ^ ec[j];
                }
                if (acc != 0)
                {
                    return false;
                }
            }
            return true;
        }

        private static VersionSpec SelectVersion(int byteLen)
        {
            for (int i = 0; i < VersionSpecs.Length; i++)
            {
                if (byteLen <= VersionSpecs[i].MaxByteCapacity)
                {
                    return VersionSpecs[i];
                }
            }
            throw new ArgumentException("QR payload exceeds Version 10-M capacity (213 bytes).", "data");
        }

        private static byte[] BuildDataCodewords(byte[] data, VersionSpec spec)
        {
            List<bool> bits = new List<bool>(spec.DataCodewords * 8);
            // Byte mode indicator: 0100
            AppendBits(bits, 0x04, 4);
            // Character count indicator: 8 bits for V1..V9, 16 bits for V10+
            int countBits = spec.Version >= 10 ? 16 : 8;
            AppendBits(bits, data.Length, countBits);

            for (int i = 0; i < data.Length; i++)
            {
                AppendBits(bits, data[i], 8);
            }

            int capacityBits = spec.DataCodewords * 8;
            int terminator = Math.Min(4, capacityBits - bits.Count);
            AppendBits(bits, 0, terminator);

            while ((bits.Count % 8) != 0)
            {
                bits.Add(false);
            }

            byte[] codewords = new byte[spec.DataCodewords];
            int byteIndex = 0;
            for (int i = 0; i < bits.Count; i += 8)
            {
                int b = 0;
                for (int j = 0; j < 8; j++)
                {
                    b = (b << 1) | (bits[i + j] ? 1 : 0);
                }
                codewords[byteIndex++] = (byte)b;
            }

            bool toggle = true;
            while (byteIndex < spec.DataCodewords)
            {
                codewords[byteIndex++] = toggle ? (byte)0xEC : (byte)0x11;
                toggle = !toggle;
            }

            return codewords;
        }

        private static byte[] BuildErrorCorrectedStream(byte[] dataCodewords, VersionSpec spec)
        {
            int totalBlocks = spec.Group1Blocks + spec.Group2Blocks;
            byte[][] dataBlocks = new byte[totalBlocks][];
            byte[][] ecBlocks = new byte[totalBlocks][];

            int offset = 0;
            int blockIdx = 0;
            int maxDataLen = 0;

            for (int i = 0; i < spec.Group1Blocks; i++)
            {
                byte[] blk = new byte[spec.Group1DataCodewords];
                Buffer.BlockCopy(dataCodewords, offset, blk, 0, blk.Length);
                offset += blk.Length;
                dataBlocks[blockIdx] = blk;
                ecBlocks[blockIdx] = ComputeReedSolomonRemainder(blk, spec.EcCodewordsPerBlock);
                if (blk.Length > maxDataLen) maxDataLen = blk.Length;
                blockIdx++;
            }

            for (int i = 0; i < spec.Group2Blocks; i++)
            {
                byte[] blk = new byte[spec.Group2DataCodewords];
                Buffer.BlockCopy(dataCodewords, offset, blk, 0, blk.Length);
                offset += blk.Length;
                dataBlocks[blockIdx] = blk;
                ecBlocks[blockIdx] = ComputeReedSolomonRemainder(blk, spec.EcCodewordsPerBlock);
                if (blk.Length > maxDataLen) maxDataLen = blk.Length;
                blockIdx++;
            }

            int totalCodewords = spec.DataCodewords + totalBlocks * spec.EcCodewordsPerBlock;
            byte[] result = new byte[totalCodewords];
            int outPos = 0;

            for (int col = 0; col < maxDataLen; col++)
            {
                for (int b = 0; b < totalBlocks; b++)
                {
                    if (col < dataBlocks[b].Length)
                    {
                        result[outPos++] = dataBlocks[b][col];
                    }
                }
            }

            for (int col = 0; col < spec.EcCodewordsPerBlock; col++)
            {
                for (int b = 0; b < totalBlocks; b++)
                {
                    result[outPos++] = ecBlocks[b][col];
                }
            }

            return result;
        }

        private static byte[] BuildGeneratorPolynomial(int degree)
        {
            byte[] poly = new byte[degree + 1];
            poly[0] = 1;
            for (int i = 0; i < degree; i++)
            {
                int root = GfExp[i];
                for (int j = i + 1; j >= 1; j--)
                {
                    poly[j] = (byte)(poly[j] ^ GfMul(poly[j - 1], root));
                }
            }
            return poly;
        }

        private static int GfMul(int a, int b)
        {
            if (a == 0 || b == 0) return 0;
            return GfExp[GfLog[a] + GfLog[b]];
        }

        private static void AppendBits(List<bool> bits, int value, int count)
        {
            for (int i = count - 1; i >= 0; i--)
            {
                bits.Add(((value >> i) & 1) != 0);
            }
        }

        private static void PlaceFunctionPatterns(bool[,] modules, bool[,] isFunction, VersionSpec spec, int size)
        {
            // Finder patterns + separators
            PlaceFinderPattern(modules, isFunction, 0, 0, size);
            PlaceFinderPattern(modules, isFunction, 0, size - 7, size);
            PlaceFinderPattern(modules, isFunction, size - 7, 0, size);

            // Alignment patterns
            int[] centers = spec.AlignmentCenters;
            for (int i = 0; i < centers.Length; i++)
            {
                for (int j = 0; j < centers.Length; j++)
                {
                    int r = centers[i];
                    int c = centers[j];
                    bool overlapsTopLeft = (i == 0 && j == 0);
                    bool overlapsTopRight = (i == 0 && j == centers.Length - 1);
                    bool overlapsBottomLeft = (i == centers.Length - 1 && j == 0);
                    if (overlapsTopLeft || overlapsTopRight || overlapsBottomLeft)
                    {
                        continue;
                    }
                    PlaceAlignmentPattern(modules, isFunction, r, c);
                }
            }

            // Timing patterns
            for (int i = 8; i < size - 8; i++)
            {
                bool dark = (i % 2) == 0;
                modules[6, i] = dark;
                isFunction[6, i] = true;
                modules[i, 6] = dark;
                isFunction[i, 6] = true;
            }

            // Dark module
            modules[size - 8, 8] = true;
            isFunction[size - 8, 8] = true;

            // Reserve format information areas
            for (int i = 0; i <= 8; i++)
            {
                if (i != 6)
                {
                    isFunction[8, i] = true;
                    isFunction[i, 8] = true;
                }
            }
            for (int i = size - 8; i < size; i++)
            {
                isFunction[8, i] = true;
            }
            for (int i = size - 7; i < size; i++)
            {
                isFunction[i, 8] = true;
            }

            // Reserve version information areas (V >= 7)
            if (spec.Version >= 7)
            {
                for (int i = 0; i < 6; i++)
                {
                    for (int j = 0; j < 3; j++)
                    {
                        isFunction[i, size - 11 + j] = true;
                        isFunction[size - 11 + j, i] = true;
                    }
                }
            }
        }

        private static void PlaceFinderPattern(bool[,] modules, bool[,] isFunction, int top, int left, int size)
        {
            for (int dr = -1; dr <= 7; dr++)
            {
                for (int dc = -1; dc <= 7; dc++)
                {
                    int r = top + dr;
                    int c = left + dc;
                    if (r < 0 || r >= size || c < 0 || c >= size)
                    {
                        continue;
                    }
                    bool inFinder = dr >= 0 && dr <= 6 && dc >= 0 && dc <= 6;
                    bool dark = false;
                    if (inFinder)
                    {
                        bool onOuter = (dr == 0 || dr == 6 || dc == 0 || dc == 6);
                        bool inCenter = (dr >= 2 && dr <= 4 && dc >= 2 && dc <= 4);
                        dark = onOuter || inCenter;
                    }
                    modules[r, c] = dark;
                    isFunction[r, c] = true;
                }
            }
        }

        private static void PlaceAlignmentPattern(bool[,] modules, bool[,] isFunction, int centerR, int centerC)
        {
            for (int dr = -2; dr <= 2; dr++)
            {
                for (int dc = -2; dc <= 2; dc++)
                {
                    int dist = Math.Max(Math.Abs(dr), Math.Abs(dc));
                    modules[centerR + dr, centerC + dc] = (dist == 0 || dist == 2);
                    isFunction[centerR + dr, centerC + dc] = true;
                }
            }
        }

        private static void PlaceDataBits(bool[,] modules, bool[,] isFunction, byte[] data, int remainderBits, int size)
        {
            int totalBits = data.Length * 8 + remainderBits;
            int bitIndex = 0;
            bool upward = true;

            for (int right = size - 1; right >= 1; right -= 2)
            {
                if (right == 6)
                {
                    right = 5;
                }
                for (int step = 0; step < size; step++)
                {
                    int row = upward ? (size - 1 - step) : step;
                    for (int offset = 0; offset < 2; offset++)
                    {
                        int col = right - offset;
                        if (isFunction[row, col])
                        {
                            continue;
                        }
                        bool dark = false;
                        if (bitIndex < data.Length * 8)
                        {
                            int b = data[bitIndex >> 3];
                            dark = ((b >> (7 - (bitIndex & 7))) & 1) != 0;
                        }
                        else if (bitIndex < totalBits)
                        {
                            dark = false;
                        }
                        modules[row, col] = dark;
                        bitIndex++;
                    }
                }
                upward = !upward;
            }
        }

        private static void ApplyMask(bool[,] modules, bool[,] isFunction, int mask, int size)
        {
            for (int r = 0; r < size; r++)
            {
                for (int c = 0; c < size; c++)
                {
                    if (isFunction[r, c]) continue;
                    bool invert;
                    switch (mask)
                    {
                        case 0: invert = ((r + c) % 2) == 0; break;
                        case 1: invert = (r % 2) == 0; break;
                        case 2: invert = (c % 3) == 0; break;
                        case 3: invert = ((r + c) % 3) == 0; break;
                        case 4: invert = (((r / 2) + (c / 3)) % 2) == 0; break;
                        case 5: invert = (((r * c) % 2) + ((r * c) % 3)) == 0; break;
                        case 6: invert = ((((r * c) % 2) + ((r * c) % 3)) % 2) == 0; break;
                        case 7: invert = ((((r + c) % 2) + ((r * c) % 3)) % 2) == 0; break;
                        default: invert = false; break;
                    }
                    if (invert)
                    {
                        modules[r, c] = !modules[r, c];
                    }
                }
            }
        }

        private static void WriteFormatInformation(bool[,] modules, int maskPattern, int size)
        {
            int bits = ComputeFormatBits(maskPattern);

            // Copy 1 (around top-left finder)
            for (int i = 0; i <= 5; i++)
            {
                modules[8, i] = ((bits >> (14 - i)) & 1) != 0;
            }
            modules[8, 7] = ((bits >> 8) & 1) != 0;
            modules[8, 8] = ((bits >> 7) & 1) != 0;
            modules[7, 8] = ((bits >> 6) & 1) != 0;
            for (int i = 0; i <= 5; i++)
            {
                modules[5 - i, 8] = ((bits >> (5 - i)) & 1) != 0;
            }

            // Copy 2 (bottom-left vertical and top-right horizontal)
            for (int i = 0; i < 7; i++)
            {
                modules[size - 1 - i, 8] = ((bits >> (14 - i)) & 1) != 0;
            }
            for (int i = 0; i < 8; i++)
            {
                modules[8, size - 8 + i] = ((bits >> (7 - i)) & 1) != 0;
            }
        }

        private static void WriteVersionInformation(bool[,] modules, int version, int size)
        {
            int bits = ComputeVersionBits(version);
            for (int i = 0; i < 18; i++)
            {
                bool dark = ((bits >> i) & 1) != 0;
                int a = size - 11 + (i % 3);
                int b = i / 3;
                modules[b, a] = dark;
                modules[a, b] = dark;
            }
        }

        private static int CalculatePenalty(bool[,] modules, int size)
        {
            int penalty = 0;

            // Rule 1: runs of 5+ identical modules in rows and columns
            for (int r = 0; r < size; r++)
            {
                int run = 1;
                for (int c = 1; c < size; c++)
                {
                    if (modules[r, c] == modules[r, c - 1])
                    {
                        run++;
                    }
                    else
                    {
                        if (run >= 5) penalty += 3 + (run - 5);
                        run = 1;
                    }
                }
                if (run >= 5) penalty += 3 + (run - 5);
            }

            for (int c = 0; c < size; c++)
            {
                int run = 1;
                for (int r = 1; r < size; r++)
                {
                    if (modules[r, c] == modules[r - 1, c])
                    {
                        run++;
                    }
                    else
                    {
                        if (run >= 5) penalty += 3 + (run - 5);
                        run = 1;
                    }
                }
                if (run >= 5) penalty += 3 + (run - 5);
            }

            // Rule 2: 2x2 blocks of identical color
            for (int r = 0; r < size - 1; r++)
            {
                for (int c = 0; c < size - 1; c++)
                {
                    bool v = modules[r, c];
                    if (v == modules[r, c + 1] && v == modules[r + 1, c] && v == modules[r + 1, c + 1])
                    {
                        penalty += 3;
                    }
                }
            }

            // Rule 3: finder-like 1:1:3:1:1 pattern with 4 light modules on either side
            for (int r = 0; r < size; r++)
            {
                for (int c = 0; c <= size - 11; c++)
                {
                    if (MatchesFinderLikeRow(modules, r, c)) penalty += 40;
                }
            }
            for (int c = 0; c < size; c++)
            {
                for (int r = 0; r <= size - 11; r++)
                {
                    if (MatchesFinderLikeCol(modules, r, c)) penalty += 40;
                }
            }

            // Rule 4: balance of dark modules
            int darkCount = 0;
            int total = size * size;
            for (int r = 0; r < size; r++)
            {
                for (int c = 0; c < size; c++)
                {
                    if (modules[r, c]) darkCount++;
                }
            }
            int percent = (darkCount * 100) / total;
            int prev5 = (percent / 5) * 5;
            int next5 = prev5 + 5;
            int diff = Math.Min(Math.Abs(prev5 - 50), Math.Abs(next5 - 50));
            penalty += (diff / 5) * 10;

            return penalty;
        }

        private static bool MatchesFinderLikeRow(bool[,] m, int r, int c)
        {
            bool a = m[r, c] && !m[r, c + 1] && m[r, c + 2] && m[r, c + 3] && m[r, c + 4]
                && !m[r, c + 5] && m[r, c + 6] && !m[r, c + 7] && !m[r, c + 8] && !m[r, c + 9] && !m[r, c + 10];
            bool b = !m[r, c] && !m[r, c + 1] && !m[r, c + 2] && !m[r, c + 3] && m[r, c + 4]
                && !m[r, c + 5] && m[r, c + 6] && m[r, c + 7] && m[r, c + 8] && !m[r, c + 9] && m[r, c + 10];
            return a || b;
        }

        private static bool MatchesFinderLikeCol(bool[,] m, int r, int c)
        {
            bool a = m[r, c] && !m[r + 1, c] && m[r + 2, c] && m[r + 3, c] && m[r + 4, c]
                && !m[r + 5, c] && m[r + 6, c] && !m[r + 7, c] && !m[r + 8, c] && !m[r + 9, c] && !m[r + 10, c];
            bool b = !m[r, c] && !m[r + 1, c] && !m[r + 2, c] && !m[r + 3, c] && m[r + 4, c]
                && !m[r + 5, c] && m[r + 6, c] && m[r + 7, c] && m[r + 8, c] && !m[r + 9, c] && m[r + 10, c];
            return a || b;
        }
    }
}
