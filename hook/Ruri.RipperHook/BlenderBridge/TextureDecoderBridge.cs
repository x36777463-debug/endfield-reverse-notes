// TextureDecoderBridge —— Texture2D 压缩数据 → PNG
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AnimeStudio;

namespace Ruri.RipperHook.BlenderBridge
{
    public static class TextureDecoderBridge
    {
        private delegate bool Dec4(ReadOnlySpan<byte> src, int w, int h, Span<byte> dst);
        private delegate bool Dec5(ReadOnlySpan<byte> src, int w, int h, int bw, int bh, Span<byte> dst);

        private static MethodInfo[] _decoders;

        private static void LoadDecoders()
        {
            if (_decoders != null) return;
            var list = new List<MethodInfo>();
            try
            {
                var asm = Assembly.LoadFrom(Path.Combine(
                    Path.GetDirectoryName(typeof(TextureDecoderBridge).Assembly.Location) ?? ".",
                    "Texture2DDecoderWrapper.dll"));
                var t = asm.GetTypes().FirstOrDefault(x => x.Name == "TextureDecoder");
                if (t != null) list.AddRange(t.GetMethods(BindingFlags.Public | BindingFlags.Static));
            }
            catch (Exception e) { Console.WriteLine("[Tex] 载入解码器失败: " + e.Message); }
            _decoders = list.ToArray();
            Console.WriteLine($"[Tex] 解码器方法 {_decoders.Length} 个");
        }

        /// <summary>按 TextureFormat 解码成 RGBA32</summary>
        public static byte[] Decode(string format, byte[] data, int w, int h)
        {
            LoadDecoders();
            if (data == null || data.Length == 0 || w <= 0 || h <= 0) return null;
            var fmt = (format ?? "").ToLowerInvariant();

            string method = null;
            switch (fmt)
            {
                case "dxt1": method = "DecodeDXT1"; break;
                case "dxt5": method = "DecodeDXT5"; break;
                case "etc2_rgb": case "etc2": method = "DecodeETC2"; break;
                case "etc2_rgba1": method = "DecodeETC2A1"; break;
                case "etc2_rgba8": method = "DecodeETC2A8"; break;
                case "etc_rgb4": method = "DecodeETC1"; break;
                case "bc4": method = "DecodeBC4"; break;
                case "bc5": method = "DecodeBC5"; break;
                case "bc6h": method = "DecodeBC6"; break;
                case "bc7": method = "DecodeBC7"; break;
                case "eac_r": method = "DecodeEACR"; break;
                case "eac_rg": method = "DecodeEACRG"; break;
                case "astc_4x4": case "astc_5x5": case "astc_6x6":
                case "astc_8x8": case "astc_10x10": case "astc_12x12": method = "DecodeASTC"; break;
                case "rgba32": case "argb32":
                    return data.Length >= w * h * 4 ? data.Take(w * h * 4).ToArray() : null;
                case "rgb24":
                    {
                        if (data.Length < w * h * 3) return null;
                        var o = new byte[w * h * 4];
                        for (int i = 0, j = 0; i < w * h; i++, j += 3)
                        { o[i * 4] = data[j]; o[i * 4 + 1] = data[j + 1]; o[i * 4 + 2] = data[j + 2]; o[i * 4 + 3] = 255; }
                        return o;
                    }
            }
            if (method == null) { Console.WriteLine($"[Tex] 未支持格式 {format}"); return null; }

            var m = _decoders.FirstOrDefault(x => x.Name == method);
            if (m == null) { Console.WriteLine($"[Tex] 缺解码方法 {method}"); return null; }

            var outBuf = new byte[w * h * 4];
            try
            {
                var ps = m.GetParameters();
                bool ok;
                if (ps.Length == 5)
                {
                    var d = (Dec5)m.CreateDelegate(typeof(Dec5));
                    ok = d(data, w, h, 4, 4, outBuf);
                }
                else if (ps.Length == 4)
                {
                    var d = (Dec4)m.CreateDelegate(typeof(Dec4));
                    ok = d(data, w, h, outBuf);
                }
                else return null;
                return ok ? outBuf : null;
            }
            catch (Exception e) { Console.WriteLine($"[Tex] {method} 失败: {(e.InnerException ?? e).Message}"); return null; }
        }

        /// <summary>RGBA → PNG（手写编码器，不依赖 ImageSharp）</summary>
        public static byte[] ToPng(byte[] rgba, int w, int h)
        {
            if (rgba == null || w <= 0 || h <= 0) return null;
            try
            {
                // 原始扫描行：每行前 1 字节 filter=0
                var raw = new byte[h * (w * 4 + 1)];
                for (int y = 0; y < h; y++)
                {
                    raw[y * (w * 4 + 1)] = 0;
                    int srcRow = (h - 1 - y) * w * 4;          // Unity bottom-up → PNG top-down
                    Buffer.BlockCopy(rgba, srcRow, raw, y * (w * 4 + 1) + 1, w * 4);
                }
                byte[] compressed;
                using (var ms = new MemoryStream())
                {
                    using (var z = new System.IO.Compression.ZLibStream(ms, System.IO.Compression.CompressionLevel.Fastest, true))
                        z.Write(raw, 0, raw.Length);
                    compressed = ms.ToArray();
                }

                using var outMs = new MemoryStream();
                outMs.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);

                void Chunk(string type, byte[] data)
                {
                    var len = BitConverter.GetBytes(data.Length);
                    Array.Reverse(len);
                    outMs.Write(len, 0, 4);
                    var tb = System.Text.Encoding.ASCII.GetBytes(type);
                    outMs.Write(tb, 0, 4);
                    outMs.Write(data, 0, data.Length);
                    uint crc = Crc32(tb, data);
                    var cb = BitConverter.GetBytes(crc);
                    Array.Reverse(cb);
                    outMs.Write(cb, 0, 4);
                }

                var ihdr = new byte[13];
                var wb = BitConverter.GetBytes(w); Array.Reverse(wb); Buffer.BlockCopy(wb, 0, ihdr, 0, 4);
                var hb = BitConverter.GetBytes(h); Array.Reverse(hb); Buffer.BlockCopy(hb, 0, ihdr, 4, 4);
                ihdr[8] = 8;    // bit depth
                ihdr[9] = 6;    // RGBA
                ihdr[10] = 0; ihdr[11] = 0; ihdr[12] = 0;
                Chunk("IHDR", ihdr);
                Chunk("IDAT", compressed);
                Chunk("IEND", Array.Empty<byte>());
                return outMs.ToArray();
            }
            catch (Exception e) { Console.WriteLine("[Tex] PNG 编码失败: " + e.Message); return null; }
        }

        private static uint[] _crcTable;
        private static uint Crc32(byte[] a, byte[] b)
        {
            if (_crcTable == null)
            {
                _crcTable = new uint[256];
                for (uint i = 0; i < 256; i++)
                {
                    uint c = i;
                    for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                    _crcTable[i] = c;
                }
            }
            uint crc = 0xFFFFFFFFu;
            foreach (var x in a) crc = _crcTable[(crc ^ x) & 0xFF] ^ (crc >> 8);
            foreach (var x in b) crc = _crcTable[(crc ^ x) & 0xFF] ^ (crc >> 8);
            return crc ^ 0xFFFFFFFFu;
        }
        /// <summary>从 image_data 取压缩字节</summary>
        public static byte[] ImageBytes(object texture)
        {
            var t = texture.GetType();
            var field = t.GetField("image_data", BindingFlags.Public | BindingFlags.Instance);
            var res = field?.GetValue(texture);
            if (res == null) return null;

            // 反射找出能得到 byte[] 的成员
            var rt = res.GetType();
            foreach (var m in rt.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                if (m.GetParameters().Length != 0) continue;
                if (m.ReturnType != typeof(byte[])) continue;
                try { var v = (byte[])m.Invoke(res, null); if (v != null && v.Length > 0) return v; } catch { }
            }
            foreach (var f in rt.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (f.FieldType != typeof(byte[])) continue;
                try { var v = (byte[])f.GetValue(res); if (v != null && v.Length > 0) return v; } catch { }
            }
            // 退化：整体读
            try
            {
                var sizeF = t.GetField("m_CompleteImageSize", BindingFlags.Public | BindingFlags.Instance);
                int size = sizeF != null ? Convert.ToInt32(sizeF.GetValue(texture)) : 0;
                if (size > 0)
                {
                    var rm = rt.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                               .FirstOrDefault(mm => mm.Name.ToLower().Contains("read") && mm.GetParameters().Length >= 1);
                    if (rm != null) { var v = (byte[])rm.Invoke(res, new object[] { size }); if (v != null) return v; }
                }
            }
            catch { }
            return null;
        }
    }
}
