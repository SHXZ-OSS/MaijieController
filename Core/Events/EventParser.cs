using System.Text;
using System.Linq;

namespace MaijieController;

public sealed record CardPayload(int Type, string Card);
public sealed record DeskPayload(int Desk, int Type, bool IsTeacher);

/// <summary>从串口字节流里切出事件帧。调用方只需维护一个滚动缓冲。</summary>
public static class EventParser
{
    private readonly record struct Candidate(int Index, int Consume, ControllerEvent Event);

    public static bool TryParse(IReadOnlyList<byte> buffer, out ControllerEvent? ev, out int consume)
    {
        ev = null;
        consume = 0;
        if (buffer.Count == 0) return false;

        Candidate? best = null;

        void Consider(int index, int take, ControllerEvent e)
        {
            if (index < 0) return;
            if (best is null || index < best.Value.Index)
            {
                best = new Candidate(index, take, e);
            }
        }

        // ---- 文本信令 ----
        int i = Find(buffer, MjProtocol.PowerOff74);
        if (i >= 0 && buffer.Count >= i + 12)
        {
            Consider(i, 12, new ControllerEvent(ControllerEventKind.PowerOff,
                "中控请求关机", DateTime.Now));
        }

        i = Find(buffer, MjProtocol.PowerOff73);
        if (i >= 0 && buffer.Count >= i + 12)
        {
            Consider(i, 12, new ControllerEvent(ControllerEventKind.PowerOff,
                "中控请求关机", DateTime.Now));
        }

        i = Find(buffer, MjProtocol.DelayPrefix);
        if (i >= 0 && buffer.Count >= i + 20)
        {
            var digits = new byte[4];
            for (int k = 0; k < 4; k++) digits[k] = buffer[i + 16 + k];
            int take = 20;
            // 兼容设备在 4 位数字后跟 \r\n / \n
            while (i + take < buffer.Count &&
                   (buffer[i + take] == 0x0A || buffer[i + take] == 0x0D))
            {
                take++;
            }

            if (digits[0] == (byte)'F' && digits[1] == (byte)'F' && digits[2] == (byte)'F' && digits[3] == (byte)'F')
            {
                Consider(i, take, new ControllerEvent(ControllerEventKind.PowerOffDelayCancelled,
                    "取消延时关机", DateTime.Now));
            }
            else if (digits.All(d => d is >= (byte)'0' and <= (byte)'9'))
            {
                int d1 = digits[0] - '0';
                int d2 = digits[1] - '0';
                int d3 = digits[2] - '0';
                int d4 = digits[3] - '0';
                int seconds = d1 * 600 + d2 * 60 + d3 * 10 + d4;
                if (seconds > 1200) seconds = 1200;
                Consider(i, take, new ControllerEvent(ControllerEventKind.PowerOffDelayed,
                    $"延时关机：{seconds} 秒后", DateTime.Now, seconds));
            }
        }

        i = Find(buffer, MjProtocol.UsbOn);
        if (i >= 0 && buffer.Count >= i + 10)
        {
            Consider(i, 10, new ControllerEvent(ControllerEventKind.WhiteboardOn,
                "白板已开启", DateTime.Now));
        }

        i = Find(buffer, MjProtocol.UsbOff);
        if (i >= 0 && buffer.Count >= i + 11)
        {
            Consider(i, 11, new ControllerEvent(ControllerEventKind.WhiteboardOff,
                "白板已关闭", DateTime.Now));
        }

        // ---- 刷卡：AA tt AA 03 41/42 LL card... ----
        for (int p = 0; p + 6 <= buffer.Count; p++)
        {
            if (buffer[p] != 0xAA) continue;
            int type = buffer[p + 1];
            if (type is < 3 or > 7) continue;
            if (buffer[p + 2] != 0xAA || buffer[p + 3] != 0x03) continue;
            if (buffer[p + 4] != 0x41 && buffer[p + 4] != 0x42) continue;

            int len = buffer[p + 5];
            int total = 6 + len;
            if (p + total > buffer.Count) break;

            var card = new byte[len];
            for (int k = 0; k < len; k++) card[k] = buffer[p + 6 + k];
            var hex = MjProtocol.ToHex(card);
            Consider(p, total, new ControllerEvent(ControllerEventKind.Card,
                $"刷卡 {hex}", DateTime.Now, new CardPayload(type, hex)));
            break;
        }

        // ---- 摄像头 2A 5 字节 ----
        for (int p = 0; p + 5 <= buffer.Count; p++)
        {
            if (buffer[p] != 0x2A) continue;
            uint key = ((uint)buffer[p] << 24) | ((uint)buffer[p + 1] << 16) |
                       ((uint)buffer[p + 2] << 8) | buffer[p + 3];
            key = (key << 8) | buffer[p + 4];
            if (MjProtocol.CameraFrames.TryGetValue(key, out var name))
            {
                Consider(p, 5, new ControllerEvent(ControllerEventKind.Camera,
                    $"摄像头: {name}", DateTime.Now, name));
                break;
            }
        }

        // ---- 学生桌：AA 05 DN ~DN TT b5 b6 FE 1F ----
        for (int p = 0; p + 9 <= buffer.Count; p++)
        {
            if (buffer[p] != 0xAA || buffer[p + 1] != 0x05) continue;
            if (buffer[p + 7] != 0xFE || buffer[p + 8] != 0x1F) continue;
            if (buffer[p + 2] + buffer[p + 3] != 255) continue;
            int desk = buffer[p + 2];
            int tt = buffer[p + 4];
            if (tt > 11) continue;
            Consider(p, 9, new ControllerEvent(ControllerEventKind.StudentDesk,
                $"学生桌 {desk}: {DeskTypeName(tt)}", DateTime.Now, new DeskPayload(desk, tt, false)));
            break;
        }

        // ---- 教师无线麦：AA BB 37 39 30 3x FE 1F ----
        for (int p = 0; p + 8 <= buffer.Count; p++)
        {
            if (buffer[p] != 0xAA || buffer[p + 1] != 0xBB) continue;
            if (buffer[p + 2] != 37 || buffer[p + 3] != 39 || buffer[p + 4] != 48) continue;
            if (buffer[p + 6] != 0xFE || buffer[p + 7] != 0x1F) continue;
            int code = buffer[p + 5];
            var name = code switch
            {
                51 or 55 => "全屏",
                52 or 56 => "本屏",
                53 or 54 => "锁定分组",
                _ => null
            };
            if (name is null) continue;
            Consider(p, 8, new ControllerEvent(ControllerEventKind.TeacherMic,
                $"教师麦: {name}", DateTime.Now, new DeskPayload(0, code, true)));
            break;
        }

        if (best is null) return false;

        var hit = best.Value;
        ev = hit.Event with
        {
            RawFrame = buffer.Skip(hit.Index).Take(hit.Consume).ToArray()
        };
        // 连同事件前面的前导垃圾一起丢掉，避免同一帧被反复匹配
        consume = hit.Index + hit.Consume;
        return true;
    }

    private static int Find(IReadOnlyList<byte> buffer, byte[] needle)
    {
        for (int i = 0; i + needle.Length <= buffer.Count; i++)
        {
            bool ok = true;
            for (int j = 0; j < needle.Length; j++)
            {
                if (buffer[i + j] != needle[j]) { ok = false; break; }
            }
            if (ok) return i;
        }
        return -1;
    }

    private static string DeskTypeName(int tt) => tt switch
    {
        0 => "无",
        1 => "本屏",
        2 => "教师屏",
        3 => "全屏",
        4 => "视频展台",
        5 => "无线投屏",
        6 => "本机电脑",
        7 => "电源",
        8 => "视频展台灯",
        9 => "笔记本 1",
        10 => "笔记本 2",
        11 => "笔记本 3",
        _ => "未知"
    };
}
