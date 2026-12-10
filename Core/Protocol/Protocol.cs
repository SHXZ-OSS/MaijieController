using System.Text;

namespace MaijieController;

/// <summary>迈杰/Adder 中控串口协议：帧构造、校验、解析。</summary>
public static class MjProtocol
{
    public static readonly byte[] Handshake = { 0xAA, 0x03, 0x00, 0x18, 0x01, 0x01, 0x01, 0xFE, 0x1F };
    public static readonly byte[] WriteAck = { 0x6F, 0x6B, 0x21, 0x0A, 0x0D };
    public static readonly byte[] MacHeader = { 0xCC, 0x99, 0x6D, 0x61, 0x63, 0x20 };
    public static readonly byte[] MacRequest = { 0xAA, 0xBB, 0x00, 0x01, 0x02, 0x05, 0xFE, 0x1F };

    public static readonly byte[] PowerOff74 = Encoding.ASCII.GetBytes("55006974 ok\n");
    public static readonly byte[] PowerOff73 = Encoding.ASCII.GetBytes("55006973 ok\n");
    public static readonly byte[] DelayPrefix = Encoding.ASCII.GetBytes("POWER-DELAY-OFF-");
    public static readonly byte[] UsbOn = Encoding.ASCII.GetBytes("BB_USB-ON\r");
    public static readonly byte[] UsbOff = Encoding.ASCII.GetBytes("BB_USB-OFF\r");

    public static readonly IReadOnlyDictionary<uint, string> CameraFrames = new Dictionary<uint, string>
    {
        [Key(0x2A, 0x00, 0x06, 0x55, 0x85)] = "打开摄像头/取景",
        [Key(0x2A, 0x01, 0x04, 0x00, 0x2F)] = "放大画面",
        [Key(0x2A, 0x01, 0x05, 0x00, 0x30)] = "缩小画面",
        [Key(0x2A, 0x01, 0x06, 0x00, 0x31)] = "停止",
        [Key(0x2A, 0x03, 0x00, 0x00, 0x2D)] = "增加亮度",
        [Key(0x2A, 0x03, 0x01, 0x00, 0x2E)] = "减小亮度",
        [Key(0x2A, 0x04, 0x07, 0x00, 0x35)] = "旋转 0°",
        [Key(0x2A, 0x04, 0x07, 0x01, 0x36)] = "旋转 90°",
        [Key(0x2A, 0x04, 0x07, 0x02, 0x37)] = "旋转 180°",
        [Key(0x2A, 0x04, 0x07, 0x03, 0x38)] = "旋转 270°",
        [Key(0x2A, 0x04, 0x03, 0x01, 0x32)] = "冻结画面",
        [Key(0x2A, 0x04, 0x03, 0x00, 0x31)] = "解除冻结"
    };

    public static uint Key(params byte[] b)
    {
        uint k = 0;
        foreach (var x in b) k = (k << 8) | x;
        return k;
    }

    public static byte[] BuildRead(byte[] address, byte regions)
    {
        if (address.Length != 3) throw new ArgumentException("地址必须是 3 字节", nameof(address));
        return new byte[] { 0xBB, 0x23, address[0], address[1], address[2], regions, regions, 0xFE, 0x1F };
    }

    public static byte[] BuildWrite(byte[] address, byte regions, byte[] content)
    {
        if (address.Length != 3) throw new ArgumentException("地址必须是 3 字节", nameof(address));
        if (content.Length != 512 * regions) throw new ArgumentException("数据长度必须等于 512×区数", nameof(content));

        var frame = new byte[7 + content.Length + 4];
        frame[0] = 0xBB;
        frame[1] = 0x30;
        Array.Copy(address, 0, frame, 2, 3);
        frame[5] = regions;
        frame[6] = regions;
        Array.Copy(content, 0, frame, 7, content.Length);

        byte xor = 0;
        for (int i = 0; i < frame.Length - 4; i++) xor ^= frame[i];
        frame[^4] = xor;
        frame[^3] = xor;
        frame[^2] = 0xFE;
        frame[^1] = 0x1F;
        return frame;
    }

    public static byte[] BuildPower(bool on)
    {
        // AA BB 30 36 30 31/30 FE 1F
        return new byte[] { 0xAA, 0xBB, 0x30, 0x36, 0x30, (byte)(on ? 0x31 : 0x30), 0xFE, 0x1F };
    }

    public static bool CheckFrame521(IReadOnlyList<byte> frame)
    {
        if (frame.Count <= 9) return false;
        byte xor = 0;
        for (int i = 0; i < frame.Count - 2; i++) xor ^= frame[i];
        return xor == frame[^1] && xor == frame[^2];
    }

    public static bool CheckFrameNon521(IReadOnlyList<byte> frame)
    {
        if (frame.Count <= 11) return false;
        if (frame[^1] != 0x1F || frame[^2] != 0xFE) return false;
        byte xor = 0;
        for (int i = 0; i < frame.Count - 2; i++) xor ^= frame[i];
        return xor == frame[^3] && xor == frame[^4];
    }

    public static byte[] XorDuplicate(ReadOnlySpan<byte> data)
    {
        byte xor = 0;
        foreach (var b in data) xor ^= b;
        return new[] { xor, xor };
    }

    // ---------------- 解析 ----------------

    public static string ParseVersion(byte[] frame)
    {
        if (frame.Length <= 7) return "";
        var bytes = new List<byte>();
        for (int i = 7; i < frame.Length && frame[i] != 0; i++) bytes.Add(frame[i]);
        return Encoding.ASCII.GetString(bytes.ToArray()).Trim();
    }

    public static string? ParseServer(byte[] frame)
    {
        if (frame.Length < 7) return null;
        int len = Math.Min(1024, frame.Length - 7);
        var text = Encoding.Latin1.GetString(frame, 7, len).TrimEnd('\0');
        int eq = text.IndexOf('=');
        int comma = text.IndexOf(',');
        if (eq < 0 || comma < 0 || comma <= eq) return null;
        return text.Substring(eq + 1, comma - eq - 1).Trim();
    }

    public static CardRecordInfo ParseCardInfo(byte[] frame)
    {
        if (frame.Length < 20) return new CardRecordInfo(0, "");
        short count = (short)(frame[9] | (frame[10] << 8));
        var version = Encoding.ASCII.GetString(frame, 13, 7).TrimEnd('\0');
        return new CardRecordInfo(count, version);
    }

    /// <summary>解析 02 04 00 的卡号区；长卡号跨两条记录。</summary>
    public static List<string> ParseCards(byte[] frame)
    {
        var result = new List<string>();
        if (frame.Length < 7) return result;

        int regions = frame[5];
        int dataLen = Math.Min(regions * 512, frame.Length - 7);
        var data = frame.AsSpan(7, dataLen);
        int i = 0;
        while (i + 8 <= data.Length)
        {
            byte type = data[i];
            int n = data[i + 1];
            if ((type != 1 && type != 2) || n <= 0 || n > 14)
            {
                i += 8;
                continue;
            }

            if (n <= 6)
            {
                result.Add(ToHex(data.Slice(i + 2, n)));
                i += 8;
            }
            else
            {
                if (i + 16 > data.Length) break;
                var card = new byte[n];
                data.Slice(i + 2, 6).CopyTo(card);
                data.Slice(i + 8, n - 6).CopyTo(card.AsSpan(6));
                result.Add(ToHex(card));
                i += 16;
            }
        }
        return result;
    }

    public static string ParseMac(byte[] frame)
    {
        if (frame.Length < 23) return "";
        return Encoding.ASCII.GetString(frame, 6, 17);
    }

    public static ControlCodeInfo? ParseControlCodes(byte[] frame)
    {
        if (frame.Length < 7 + 512) return null;
        var codes = new Dictionary<string, string>();

        bool isOld = frame.Length >= 2081
                     && frame[2073] == 22 && frame[2074] == 0 && frame[2075] == 64 && frame[2076] == 25
                     && frame[2077] == 1 && frame[2078] == 0 && frame[2079] == 160 && frame[2080] == 140;

        if (isOld)
        {
            int baud = frame[8];
            int parity = frame[10];
            AddOld(codes, "TV", frame, 15);
            AddOld(codes, "AirPlay", frame, 79);
            AddOld(codes, "VGA", frame, 143);
            AddOld(codes, "HDMI", frame, 207);
            AddOld(codes, "视频展台", frame, 527);
            AddOld(codes, "PC", frame, 655);
            AddOld(codes, "开机", frame, 2447);
            AddOld(codes, "关机", frame, 2511);
            return new ControlCodeInfo(true, baud, parity, codes);
        }

        {
            int baud = frame[8];
            int parity = frame[9];
            var data = frame.AsSpan(7);
            var blocks = new List<string>();
            for (int i = 0; i < 10; i++)
            {
                int off = 50 * i;
                if (off + 10 > data.Length) break;
                int len = data[off + 8];
                if (len <= 0) break;
                if (off + 10 + len > data.Length) break;
                blocks.Add(ToHex(data.Slice(off + 10, len)));
            }
            if (blocks.Count >= 2)
            {
                codes["开机"] = blocks[0];
                codes["关机"] = blocks[1];
            }

            var mapping = new Dictionary<string, int>();
            if (data.Length >= 1024 + 512)
            {
                string[] names = { "PC", "视频展台", "VGA", "HDMI", "TV", "AirPlay" };
                for (int k = 0; k < names.Length; k++)
                {
                    int idx = data[1024 + 16 * (12 + k) + 1];
                    mapping[names[k]] = idx;
                    if (idx < blocks.Count) codes[names[k]] = blocks[idx];
                }
            }
            return new ControlCodeInfo(false, baud, parity, codes) { Mapping = mapping, AllCodes = blocks };
        }
    }

    private static void AddOld(IDictionary<string, string> codes, string name, byte[] frame, int lengthOffset)
    {
        if (lengthOffset >= frame.Length) return;
        int len = frame[lengthOffset];
        int start = lengthOffset + 2;
        if (len <= 0 || start + len > frame.Length)
        {
            codes[name] = "";
            return;
        }
        codes[name] = ToHex(frame.AsSpan(start, len));
    }

    public static RecordCodeInfo? ParseRecordCodes(byte[] frame)
    {
        if (frame.Length < 7 + 128) return null;
        var data = frame.AsSpan(7);
        var codes = new Dictionary<string, string>();
        string[] names = { "end", "suspend", "start", "continue" };
        for (int i = 0; i < 4; i++)
        {
            int off = 32 * i;
            int len = data[off + 2];
            if (len > 0 && off + 3 + len <= data.Length)
            {
                codes[names[i]] = ToHex(data.Slice(off + 3, len));
            }
            else
            {
                codes[names[i]] = "";
            }
        }
        return new RecordCodeInfo(frame[8], codes);
    }

    // ---------------- 组包 ----------------

    public static byte[] BuildCardContents(IReadOnlyList<string> cards)
    {
        if (cards.Count > 3840) throw new InvalidOperationException("卡号数量超过 3840 张");

        var list = new List<byte>(30720);
        if (cards.Count == 0)
        {
            list.AddRange(new byte[30720]);
            return list.ToArray();
        }

        foreach (var card in cards)
        {
            var bytes = HexToBytes(card);
            if (bytes.Length == 0 || bytes.Length > 14)
                throw new ArgumentException($"卡号长度无效（1~28 位十六进制）：{card}");

            int n = bytes.Length;
            list.Add(1);
            list.Add((byte)n);
            list.AddRange(bytes);
            if (n <= 6)
            {
                list.AddRange(new byte[6 - n]);
            }
            else
            {
                // 16 字节：第一条 [1,n,前6字节]，第二条直接放剩余卡号 + 0 填充
                list.AddRange(new byte[14 - n]);
            }
        }

        if (list.Count < 30720) list.AddRange(new byte[30720 - list.Count]);
        if (list.Count > 30720) throw new InvalidOperationException("卡号数据超过 30KB");
        return list.ToArray();
    }

    public static byte[] BuildCardInfo(short count, int regionSize, string version)
    {
        var block = new byte[512];
        block[0] = (byte)regionSize;
        block[1] = (byte)~regionSize;
        var le = BitConverter.GetBytes(count);
        block[2] = le[0];
        block[3] = le[1];
        block[4] = (byte)~le[0];
        block[5] = (byte)~le[1];
        var v = Encoding.ASCII.GetBytes(version);
        Array.Copy(v, 0, block, 6, Math.Min(7, v.Length));
        return block;
    }

    // ---------------- 控制码组包 ----------------

    public static byte[] BuildNewControlCodeFrame(NewControlCodeWrite cfg)
    {
        var frame = new byte[512];
        int count = Math.Min(10, cfg.Entries.Count);
        for (int i = 0; i < count; i++)
        {
            var block = BuildNewCodeBlock(cfg.Entries[i], cfg.Baud, cfg.Parity);
            Array.Copy(block, 0, frame, i * 50, block.Length);
        }
        return frame;
    }

    private static byte[] BuildNewCodeBlock(NewControlCodeEntry entry, int baud, int parity)
    {
        var block = new byte[50];
        block[0] = (byte)Math.Clamp(entry.SendCount, 1, 255);
        block[1] = (byte)baud;
        block[2] = 0;
        block[3] = (byte)parity;
        block[4] = 0;
        block[5] = 0xFF;
        block[6] = 0xFF;

        var code = HexToBytes(entry.Code);
        if (code.Length > 38) throw new ArgumentException($"{entry.Name} 控制码过长（新版最多 38 字节）");
        block[8] = (byte)code.Length;
        block[9] = (byte)code.Length;
        Array.Copy(code, 0, block, 10, code.Length);
        block[10 + code.Length] = 0xFE;
        block[11 + code.Length] = 0x1F;
        return block;
    }

    public static byte[] BuildMappingFrame(IReadOnlyDictionary<string, int> mapping)
    {
        var frame = new byte[512];
        string[] names = { "PC", "视频展台", "VGA", "HDMI", "TV", "AirPlay" };
        for (int k = 0; k < names.Length; k++)
        {
            if (mapping.TryGetValue(names[k], out int index) && index >= 0 && index <= 255)
            {
                frame[16 * (12 + k) + 1] = (byte)index;
            }
        }
        return frame;
    }

    public static byte[] BuildOldControlCodeFrame(OldControlCodeWrite cfg)
    {
        var frame = new byte[2560];
        Array.Fill(frame, (byte)0xFF);

        (string Name, int Region, int Row)[] layout =
        {
            ("开机", 4, 6),
            ("关机", 4, 7),
            ("PC", 1, 2),
            ("视频展台", 1, 0),
            ("HDMI", 0, 3),
            ("VGA", 0, 2),
            ("AirPlay", 0, 1),
            ("TV", 0, 0)
        };

        foreach (var item in layout)
        {
            if (!cfg.Codes.TryGetValue(item.Name, out var code)) continue;
            int offset = 512 * item.Region + 64 * item.Row;
            WriteOldRecord(frame, offset, cfg.Baud, cfg.Parity, code);
        }
        return frame;
    }

    private static void WriteOldRecord(byte[] frame, int offset, int baud, int parity, string hex)
    {
        var code = HexToBytes(hex);
        if (code.Length > 52) throw new ArgumentException("旧版控制码最长 52 字节");

        frame[offset] = 1;
        frame[offset + 1] = (byte)baud;
        frame[offset + 2] = 0;
        frame[offset + 3] = (byte)parity;
        frame[offset + 4] = 0;
        frame[offset + 5] = 0;
        frame[offset + 6] = 0xFF;
        frame[offset + 7] = 0xFF;
        frame[offset + 8] = (byte)code.Length;
        frame[offset + 9] = (byte)code.Length;
        Array.Copy(code, 0, frame, offset + 10, code.Length);

        int end = offset + 10 + code.Length;
        frame[end] = 0xFE;
        frame[end + 1] = 0x1F;
        for (int i = end + 2; i < offset + 64; i++) frame[i] = 0;
    }

    public static byte[] BuildRecordControlCodeFrame(RecordControlCodeWrite cfg)
    {
        var frame = new byte[512];
        string[] names = { "end", "suspend", "start", "continue" };
        for (int i = 0; i < names.Length; i++)
        {
            if (!cfg.Codes.TryGetValue(names[i], out var hex)) continue;
            var code = HexToBytes(hex);
            if (code.Length > 13) throw new ArgumentException($"{names[i]} 录播控制码最长 13 字节");

            int offset = 32 * i;
            // 32 字节 = 两个 16 字节块，前缀 4 / 0
            frame[offset] = 4;
            frame[offset + 1] = (byte)cfg.Baud;
            frame[offset + 2] = (byte)code.Length;
            Array.Copy(code, 0, frame, offset + 3, code.Length);
            frame[offset + 3 + code.Length] = 0xFF;

            int second = offset + 16;
            frame[second] = 0;
            frame[second + 1] = (byte)cfg.Baud;
            frame[second + 2] = (byte)code.Length;
            Array.Copy(code, 0, frame, second + 3, code.Length);
            if (3 + code.Length + 1 < 16) frame[second + 3 + code.Length + 1] = 0xFF;
        }
        return frame;
    }

    // ---------------- 工具 ----------------

    public static byte[] HexToBytes(string hex)
    {
        hex = hex.Trim().Replace(" ", "").Replace("-", "");
        if (hex.Length == 0 || (hex.Length & 1) != 0) return Array.Empty<byte>();
        try
        {
            var bytes = new byte[hex.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            }
            return bytes;
        }
        catch
        {
            return Array.Empty<byte>();
        }
    }

    public static string ToHex(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length == 0) return "";
        var chars = new char[bytes.Length * 2];
        const string digits = "0123456789ABCDEF";
        for (int i = 0; i < bytes.Length; i++)
        {
            chars[i * 2] = digits[bytes[i] >> 4];
            chars[i * 2 + 1] = digits[bytes[i] & 0xF];
        }
        return new string(chars);
    }


    public static int Find(ReadOnlySpan<byte> haystack, ReadOnlySpan<byte> needle)
    {
        if (needle.Length == 0 || haystack.Length < needle.Length) return -1;
        return haystack.IndexOf(needle);
    }
}
