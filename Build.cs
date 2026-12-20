using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

class Build
{
    static byte[] D;
    static string enc = "utf-16be";

    static void PutDbl(List<byte> a, int off, double v)
    {
        ulong u = (ulong)BitConverter.DoubleToInt64Bits(v);
        for (int i = 0; i < 8; i++) a[off + i] = (byte)(u >> (56 - i * 8));
    }
    static void PutInt(List<byte> a, int off, int v)
    {
        a[off] = (byte)(v >> 24); a[off + 1] = (byte)(v >> 16); a[off + 2] = (byte)(v >> 8); a[off + 3] = (byte)v;
    }
    static List<byte> Slice(byte[] src, int start, int len)
    {
        var l = new List<byte>(len);
        for (int i = 0; i < len; i++) l.Add(src[start + i]);
        return l;
    }

    // replace every occurrence of [BE32 len][utf16be oldText] with newText (updating len prefix)
    static List<byte> ReplaceStr(List<byte> rec, string oldText, string newText)
    {
        byte[] pat = Pattern(oldText);
        var outp = new List<byte>(rec.Count + 16);
        int i = 0;
        while (i < rec.Count)
        {
            if (Match(rec, i, pat))
            {
                byte[] rep = Pattern(newText);
                outp.AddRange(rep);
                i += pat.Length;
            }
            else outp.Add(rec[i++]);
        }
        return outp;
    }
    static bool Match(List<byte> rec, int at, byte[] pat)
    {
        if (at + pat.Length > rec.Count) return false;
        for (int k = 0; k < pat.Length; k++) if (rec[at + k] != pat[k]) return false;
        return true;
    }
    static byte[] Pattern(string s)
    {
        var l = new List<byte>();
        int bl = s.Length * 2;
        l.Add((byte)(bl >> 24)); l.Add((byte)(bl >> 16)); l.Add((byte)(bl >> 8)); l.Add((byte)bl);
        foreach (char c in s) { l.Add((byte)(c >> 8)); l.Add((byte)(c & 0xFF)); }
        return l.ToArray();
    }

    // ---------------- lamp clone ----------------
    // donor = lamp D: 0xD49A2B len 0xA66, addr 4x_bit3.0
    static List<byte> MakeLamp(double x, double y, string reg, int seq, int id)
    {
        int st = 0xD49A2B, len = 0xA66;
        var r = Slice(D, st, len);
        // header
        PutDbl(r, 1, seq);
        // coords
        double dx = x, dy = y;
        foreach (int o in new int[] { 0xBC, 0xDC, 0xF9 }) PutDbl(r, o, dx);
        foreach (int o in new int[] { 0xC4, 0xE4, 0x101 }) PutDbl(r, o, dy);
        // ids
        PutInt(r, 0x1C3, id); PutInt(r, 0x23D, id);
        // address: donor has 4x_bit3.0
        r = ReplaceStr(r, "[Modbus_RTU_TCPIP_LAN1_1]4x_bit3.0", "[Modbus_RTU_TCPIP_LAN1_1]4x_bit" + reg + ".0");
        r = ReplaceStr(r, "3.0", reg + ".0");
        return r;
    }

    // ---------------- switch clone ----------------
    // donor = switch5: 0xD462EE len 0xE4F, addr 4x_bit5.0
    static List<byte> MakeSwitch(double x, double y, string reg, int seq, int id, bool setSeq, bool setIds)
    {
        int st = 0xD462EE, len = 0xE4F;
        var r = Slice(D, st, len);
        if (setSeq) PutDbl(r, 1, seq);
        // embedded icon position (x,y) used for drawing; w/h at 0x2E/0x36 stay 68/33
        PutDbl(r, 0x1E, x); PutDbl(r, 0x26, y);
        PutDbl(r, 0x6A6, x); PutDbl(r, 0x6AE, y);
        PutDbl(r, 0x6C7, x); PutDbl(r, 0x6CF, y);
        if (setIds) PutInt(r, 0x78B, id); PutInt(r, 0x805, id);
        r = ReplaceStr(r, "[Modbus_RTU_TCPIP_LAN1_1]4x_bit5.0", "[Modbus_RTU_TCPIP_LAN1_1]4x_bit" + reg + ".0");
        r = ReplaceStr(r, "5.0", reg + ".0");
        return r;
    }

    // ---------------- text clone ----------------
    // donor = rec17 "开关全开" 0xD4545C len 0x4D6 (4 chars)
    static List<byte> MakeText(string text, double x, double y, double w, double h, int seq, int id)
    {
        int st = 0xD4545C, len = 0x4D6;
        var r = Slice(D, st, len);
        PutDbl(r, 1, seq);
        // bbox left,top,right,bottom
        PutDbl(r, 0x16, x + 0.5); PutDbl(r, 0x1E, y + 0.5); PutDbl(r, 0x26, x + w - 0.5); PutDbl(r, 0x2E, y + h - 0.5);
        // rect
        PutDbl(r, 0x8C, x); PutDbl(r, 0x94, y); PutDbl(r, 0x9C, w); PutDbl(r, 0xA4, h);
        // ids
        PutInt(r, 0x158, id); PutInt(r, 0x1D2, id);
        r = ReplaceStr(r, "开关全开", text);
        return r;
    }

    static double EstW(string s)
    {
        double w = 0;
        foreach (char c in s) w += (c > 0x7F ? 24 : 15);
        return w;
    }

    static int FindBytes(byte[] d, byte[] pat, int from) { return FindBytes(d, pat, from, d.Length); }
    static int FindBytes(byte[] d, byte[] pat, int from, int to)
    {
        for (int i = from; i + pat.Length <= to; i++)
        {
            if (d[i] != pat[0]) continue;
            bool ok = true;
            for (int k = 1; k < pat.Length; k++) if (d[i + k] != pat[k]) { ok = false; break; }
            if (ok) return i;
        }
        return -1;
    }

    // Clone the 0x3F numeric value display (bound to 4x9 on the original manual page) into the
    // 16 cells of page 015 (单体电压总览), bound to 4x23..4x38 (单电池电压1-16).
    static byte[] AddCells(byte[] res, byte[] D)
    {
        int delta = res.Length - D.Length;
        int cntPos = 0xD846DC + delta;
        bool ok = res[cntPos] == 0 && res[cntPos + 1] == 0 && res[cntPos + 2] == 0 && res[cntPos + 3] == 0
               && res[cntPos + 4] == 1 && res[cntPos + 8] == 0x39;
        Console.WriteLine("cntPos=0x" + cntPos.ToString("X") + " check=" + ok);
        if (!ok) throw new Exception("cntPos check failed");
        int donorStart = 0xD4CBFB, donorLen = 0xB56;
        double[] colX = { 40.0, 281.0, 521.5, 761.5 };
        double[] rowY = { 127.0, 240.0, 351.0, 463.0 };
        var ms = new MemoryStream();
        ms.Write(res, 0, cntPos);
        ms.WriteByte(0); ms.WriteByte(0); ms.WriteByte(0); ms.WriteByte(16);
        for (int i = 0; i < 16; i++)
        {
            int row = i / 4, col = i % 4;
            double x = colX[col] + 78.5, y = rowY[row] + 37.5, w = 72.0, h = 22.0;
            var r = MakeValue(x, y, w, h, (23 + i).ToString(), i + 1);
            var arr = r.ToArray();
            if (i == 0) ms.Write(arr, 9, arr.Length - 9); else ms.Write(arr, 0, arr.Length);
        }
        ms.Write(res, cntPos + 4, res.Length - cntPos - 4);
        return ms.ToArray();
    }

    // 0x3F numeric value display cloned from original 手动控制页 4x9 widget, bound to word register `reg` of the gateway.
    static List<byte> MakeValue(double x, double y, double w, double h, string reg, int seq)
    {
        var r = new List<byte>();
        for (int k = 0; k < 0xB56; k++) r.Add(D[0xD4CBFB + k]);
        PutDbl(r, 1, (double)seq);
        // the 0x3F widget keeps several copies of its geometry; update all of them
        PutDbl(r, 0xB4, x); PutDbl(r, 0xBC, y); PutDbl(r, 0xC4, w); PutDbl(r, 0xCC, h);
        PutDbl(r, 0xD4, x); PutDbl(r, 0xDC, y);
        PutDbl(r, 0x18F, x); PutDbl(r, 0x197, y); PutDbl(r, 0x19F, w); PutDbl(r, 0x1A7, h);
        PutDbl(r, 0x1AF, x); PutDbl(r, 0x1B7, y);
        PutDbl(r, 0x1DC, w); PutDbl(r, 0x1E4, h);
        PutDbl(r, 0x284, x); PutDbl(r, 0x28C, y);
        r = ReplaceStr(r, "[Modbus_RTU_TCPIP_LAN1_1]4x9", "[Modbus_RTU_TCPIP_LAN1_1]4x" + reg);
        r = ReplaceStr(r, "9", reg);
        return r;
    }

    static readonly byte[] Sep = { 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 1, 0, 0 };

    // Insert new widget records in front of the existing single nav-button record of a page.
    static byte[] InsertPage(byte[] res, int regStart, int regEnd, List<List<byte>> recs, ref int delta)
    {
        int hit = -1, origCnt = 0;
        for (int i = regStart; i < regEnd - 40; i++)
        {
            bool ok = true;
            for (int k = 0; k < Sep.Length; k++) if (D[i + k] != Sep[k]) { ok = false; break; }
            if (!ok) continue;
            int c = (D[i + 19] << 24) | (D[i + 20] << 16) | (D[i + 21] << 8) | D[i + 22];
            if (c >= 1 && c <= 60 && D[i + 23] == 1 && D[i + 24] == 0 && D[i + 25] == 0 && D[i + 26] == 0) { hit = i; origCnt = c; break; }
        }
        if (hit < 0) throw new Exception("sep not found in 0x" + regStart.ToString("X"));
        int cntPos = hit + 19 + delta;
        int tagStart = hit + 23 + delta;
        int endPos = regEnd + delta;
        bool okTag = res[tagStart] == 1 && res[tagStart + 1] == 0 && res[tagStart + 2] == 0 && res[tagStart + 3] == 0;
        Console.WriteLine("InsertPage reg=0x" + regStart.ToString("X") + " cntPos=0x" + cntPos.ToString("X") + " tagOk=" + okTag + " next=0x" + res[endPos].ToString("X2") + " recs=" + recs.Count + " origCnt=" + origCnt);
        if (!okTag) throw new Exception("tag check failed");
        var ms = new MemoryStream();
        ms.Write(res, 0, cntPos);
        int total = recs.Count + origCnt;
        ms.WriteByte((byte)(total >> 24)); ms.WriteByte((byte)(total >> 16)); ms.WriteByte((byte)(total >> 8)); ms.WriteByte((byte)total);
        for (int i = 0; i < recs.Count; i++)
        {
            var arr = recs[i].ToArray();
            if (i == 0) ms.Write(arr, 9, arr.Length - 9); else ms.Write(arr, 0, arr.Length);
        }
        ms.WriteByte(1);
        ulong uv = (ulong)BitConverter.DoubleToInt64Bits((double)total);
        for (int i = 0; i < 8; i++) ms.WriteByte((byte)(uv >> (56 - i * 8)));
        ms.Write(res, tagStart, endPos - tagStart);
        ms.Write(res, endPos, res.Length - endPos);
        byte[] outb = ms.ToArray();
        delta += outb.Length - res.Length;
        return outb;
    }

    static byte[] AddPages(byte[] res)
    {
        int delta = res.Length - D.Length;
        // ---- 001 参数阈值设置 (0xD4E3D3..0xD4ED99): writable control registers ----
        {
            var recs = new List<List<byte>>(); int s = 1, id = 1;
            string[] lab = { "系统功能", "开关输出全开", "开关输出1", "开关输出2", "开关输出3", "开关输出4", "阀门控制", "动作控制" };
            string[] vr = { "0", "1", "2", "3", "4", "5", "9", "81" };
            for (int i = 0; i < 8; i++)
            {
                int col = i / 4, row = i % 4;
                double lx = (col == 0) ? 120 : 560;
                double y = 150 + row * 84;
                recs.Add(MakeText(lab[i], lx, y + 2, 150, 31.87, s++, id++));
                recs.Add(MakeValue(lx + 160, y + 6, 72, 22, vr[i], s++));
            }
            res = InsertPage(res, 0xD4E3D3, 0xD4ED99, recs, ref delta);
        }
        // ---- 002 仪表可视化 (0xD4ED99..0xD58277): original gauge template renders blank, add working value boxes ----
        {
            var recs = new List<List<byte>>(); int s = 1, id = 1;
            string[] lab = { "电池总电压", "电池总电流", "BMS温度1", "BMS温度2", "BMS温度3", "BMS温度4" };
            string[] vr = { "22", "39", "14", "15", "16", "17" };
            for (int i = 0; i < 6; i++)
            {
                int col = i / 3, row = i % 3;
                double lx = (col == 0) ? 160 : 560;
                double y = 170 + row * 90;
                recs.Add(MakeText(lab[i], lx, y + 2, 160, 31.87, s++, id++));
                recs.Add(MakeValue(lx + 175, y + 6, 72, 22, vr[i], s++));
            }
            res = InsertPage(res, 0xD4ED99, 0xD58277, recs, ref delta);
        }
        // ---- 003 报警汇总 (0xD58277..0xD58C37) ----
        {
            var recs = new List<List<byte>>(); int s = 1, id = 1;
            string[] lab = { "设备状态", "1级故障", "2级故障", "充电过快", "充电过慢", "预留" };
            string[] lr = { "18", "19", "20", "79", "80", "21" };
            for (int i = 0; i < 6; i++)
            {
                double y = 140 + i * 58;
                recs.Add(MakeLamp(300, y, lr[i], s++, id++));
                recs.Add(MakeText(lab[i], 110, y + 4, 160, 31.87, s++, id++));
            }
            string[] lab2 = { "1级故障代码", "2级故障代码", "电池输出断路位码", "过温序号位码" };
            string[] vr = { "19", "20", "77", "78" };
            for (int i = 0; i < 4; i++)
            {
                double y = 150 + i * 72;
                recs.Add(MakeText(lab2[i], 555, y + 4, 175, 31.87, s++, id++));
                recs.Add(MakeValue(745, y + 6, 72, 22, vr[i], s++));
            }
            res = InsertPage(res, 0xD58277, 0xD58C37, recs, ref delta);
        }
        // ---- 004 历史故障 (0xD58C37..0xD5ADD5): keep original alarm table, add gateway fault lamps + codes below it ----
        {
            var recs = new List<List<byte>>(); int s = 1, id = 1;
            string[] lamp = { "设备状态", "1级故障", "2级故障", "充电过快", "充电过慢" };
            string[] lr = { "18", "19", "20", "79", "80" };
            for (int i = 0; i < 5; i++)
            {
                double lx = 50 + i * 100, ly = 398;
                recs.Add(MakeLamp(lx, ly, lr[i], s++, id++));
                recs.Add(MakeText(lamp[i], lx - 22, ly + 46, 96, 31.87, s++, id++));
            }
            string[] lab2 = { "1级故障代码", "2级故障代码", "电池输出断路位码", "过温序号位码" };
            string[] vr = { "19", "20", "77", "78" };
            for (int i = 0; i < 4; i++)
            {
                double y = 398 + i * 40;
                recs.Add(MakeText(lab2[i], 555, y + 4, 180, 31.87, s++, id++));
                recs.Add(MakeValue(745, y + 6, 72, 22, vr[i], s++));
            }
            res = InsertPage(res, 0xD58C37, 0xD5ADD5, recs, ref delta);
        }
        // ---- 006 实时数据列表 (0xD5ADD5..0xD5B79D) ----
        {
            var recs = new List<List<byte>>(); int s = 1, id = 1;
            string[] lab = { "读取温度1", "读取温度2", "读取温度3", "读取温度4", "BMS温度1", "BMS温度2", "BMS温度3", "BMS温度4",
                             "电池总电压", "电池总电流", "气体传感器1", "气体传感器2", "气体传感器3", "气体传感器4", "设备状态", "1级故障代码" };
            string[] vr = { "10", "11", "12", "13", "14", "15", "16", "17", "22", "39", "56", "57", "58", "59", "18", "19" };
            for (int i = 0; i < 16; i++)
            {
                int col = i / 8, row = i % 8;
                double lx = (col == 0) ? 60 : 530;
                double y = 118 + row * 55;
                recs.Add(MakeText(lab[i], lx, y + 4, 170, 31.87, s++, id++));
                recs.Add(MakeValue(lx + 180, y + 6, 72, 22, vr[i], s++));
            }
            res = InsertPage(res, 0xD5ADD5, 0xD5B79D, recs, ref delta);
        }
        // ---- 014 菜单 (0xD5DDAF..0xD6D275): gateway live overview in free area right of bottom buttons ----
        {
            var recs = new List<List<byte>>(); int s = 1, id = 1;
            string[] lab = { "电池总电压", "电池总电流", "设备状态", "BMS温度1", "BMS温度2", "BMS温度3", "BMS温度4", "1级故障代码", "2级故障代码" };
            string[] vr = { "22", "39", "18", "14", "15", "16", "17", "19", "20" };
            for (int i = 0; i < 9; i++)
            {
                int col = i % 3, row = i / 3;
                double lx = 345 + col * 218;
                double y = 404 + row * 48;
                recs.Add(MakeText(lab[i], lx, y + 4, 132, 31.87, s++, id++));
                recs.Add(MakeValue(lx + 140, y + 6, 72, 22, vr[i], s++));
            }
            res = InsertPageEnd(res, 0xD5DDAF, 0xD6D275, recs, ref delta);
        }
        res = MoveTable004(res);
        return res;
    }

    // gw8: keep original page design templates; 001 control params restored; 002 original gauge widgets kept untouched (addresses remapped);
    // 003/006 keep template + add unified widgets; 004 keep template, drop old table, add fault widgets; 014 left clean.
    static byte[] RemoveTable004(byte[] res)
    {
        byte[] pat = { 1, 0, 0, 0, 0x47, 0, 0, 0, 0x18, 0, 1, 0, 0x0F };
        int pos = -1;
        for (int i = 0xD50000; i + pat.Length < res.Length; i++)
        {
            if (res[i] != 1) continue;
            bool ok = true;
            for (int k = 0; k < pat.Length; k++) if (res[i + k] != pat[k]) { ok = false; break; }
            if (ok) { if (pos >= 0) throw new Exception("table 0x47 not unique"); pos = i; }
        }
        if (pos < 0) throw new Exception("table 0x47 not found");
        int delta = res.Length - D.Length;
        int cntPos = 0xD58E74 + delta;
        int endPos = 0xD5ADD5 + delta;
        int recStart = cntPos + 4;
        int rec2Start = pos - 9;
        bool ok2 = res[recStart] == 1 && res[recStart + 4] == 0x39 && (res[rec2Start] == 1 || res[rec2Start] == 7);
        Console.WriteLine("RemoveTable004 tag=0x" + pos.ToString("X") + " recStart=0x" + recStart.ToString("X") + " rec2Start=0x" + rec2Start.ToString("X") + " ok=" + ok2
            + " b(recStart)=" + res[recStart].ToString("X2") + " b4=" + res[recStart + 4].ToString("X2") + " b(rec2)=" + res[rec2Start].ToString("X2"));
        if (!ok2) { return res; }
        var recs = new List<List<byte>>(); int s = 1, id = 1;
        string[] lamp = { "设备状态", "1级故障", "2级故障", "充电过快", "充电过慢" };
        string[] lr = { "18", "19", "20", "79", "80" };
        for (int i = 0; i < 5; i++)
        {
            double y = 155 + i * 70;
            recs.Add(MakeText(lamp[i], 90, y + 8, 140, 31.87, s++, id++));
            recs.Add(MakeLamp(240, y, lr[i], s++, id++));
        }
        string[] lab2 = { "1级故障代码", "2级故障代码", "电池输出断路位码", "过温序号位码" };
        string[] vr = { "19", "20", "77", "78" };
        for (int i = 0; i < 4; i++)
        {
            double y = 165 + i * 82;
            recs.Add(MakeText(lab2[i], 560, y + 4, 175, 31.87, s++, id++));
            recs.Add(MakeValue(750, y + 6, 72, 22, vr[i], s++));
        }
        int total = 1 + recs.Count;
        var ms = new MemoryStream();
        ms.Write(res, 0, cntPos);
        ms.WriteByte((byte)(total >> 24)); ms.WriteByte((byte)(total >> 16)); ms.WriteByte((byte)(total >> 8)); ms.WriteByte((byte)total);
        ms.Write(res, recStart, rec2Start - recStart);
        foreach (var r in recs) { var arr = r.ToArray(); ms.Write(arr, 0, arr.Length); }
        ms.Write(res, endPos, res.Length - endPos);
        byte[] outb = ms.ToArray();
        Console.WriteLine("RemoveTable004 rebuilt 004: keptTemplate=" + (rec2Start - recStart) + " newRecs=" + recs.Count + " total=" + total);
        return outb;
    }

    static byte[] AddPages8(byte[] res)
    {
        int delta = res.Length - D.Length;
        // 001 参数阈值设置 -> 控制参数设定
        {
            var recs = new List<List<byte>>(); int s = 1, id = 1;
            string[] lab = { "系统功能", "开关输出全开", "开关输出1", "开关输出2", "开关输出3", "开关输出4", "阀门控制", "动作控制" };
            string[] vr = { "0", "1", "2", "3", "4", "5", "9", "81" };
            for (int i = 0; i < 8; i++)
            {
                int col = i / 4, row = i % 4;
                double lx = (col == 0) ? 120 : 560;
                double y = 150 + row * 84;
                recs.Add(MakeText(lab[i], lx, y + 2, 150, 31.87, s++, id++));
                recs.Add(MakeValue(lx + 160, y + 6, 72, 22, vr[i], s++));
            }
            res = InsertPage(res, 0xD4E3D3, 0xD4ED99, recs, ref delta);
        }
        // 003 报警汇总
        {
            var recs = new List<List<byte>>(); int s = 1, id = 1;
            string[] lab = { "设备状态", "1级故障", "2级故障", "充电过快", "充电过慢", "预留" };
            string[] lr = { "18", "19", "20", "79", "80", "21" };
            for (int i = 0; i < 6; i++)
            {
                double y = 150 + i * 66;
                recs.Add(MakeText(lab[i], 90, y + 8, 140, 31.87, s++, id++));
                recs.Add(MakeLamp(240, y, lr[i], s++, id++));
            }
            string[] lab2 = { "1级故障代码", "2级故障代码", "电池输出断路位码", "过温序号位码" };
            string[] vr = { "19", "20", "77", "78" };
            for (int i = 0; i < 4; i++)
            {
                double y = 160 + i * 78;
                recs.Add(MakeText(lab2[i], 560, y + 4, 175, 31.87, s++, id++));
                recs.Add(MakeValue(750, y + 6, 72, 22, vr[i], s++));
            }
            res = InsertPage(res, 0xD58277, 0xD58C37, recs, ref delta);
        }
        // 004: drop old table only
        res = RemoveTable004(res);
        delta = res.Length - D.Length;
        // 006 实时数据列表
        {
            var recs = new List<List<byte>>(); int s = 1, id = 1;
            string[] lab = { "读取温度1", "读取温度2", "读取温度3", "读取温度4", "BMS温度1", "BMS温度2", "BMS温度3", "BMS温度4",
                             "电池总电压", "电池总电流", "气体传感器1", "气体传感器2", "气体传感器3", "气体传感器4", "设备状态", "1级故障代码" };
            string[] vr = { "10", "11", "12", "13", "14", "15", "16", "17", "22", "39", "56", "57", "58", "59", "18", "19" };
            for (int i = 0; i < 16; i++)
            {
                int col = i / 8, row = i % 8;
                double lx = (col == 0) ? 60 : 530;
                double y = 118 + row * 55;
                recs.Add(MakeText(lab[i], lx, y + 4, 170, 31.87, s++, id++));
                recs.Add(MakeValue(lx + 180, y + 6, 72, 22, vr[i], s++));
            }
            res = InsertPage(res, 0xD5ADD5, 0xD5B79D, recs, ref delta);
        }
        return res;
    }

    // gw9: gw8 + 006 wider spacing, 007 title & ranges, 014 overview top-left, 016 4-column grouping, 002 extra BMS/gas value widgets
    static byte[] AddPages9(byte[] res)
    {
        int delta = res.Length - D.Length;
        // 001
        {
            var recs = new List<List<byte>>(); int s = 1, id = 1;
            string[] lab = { "系统功能", "开关输出全开", "开关输出1", "开关输出2", "开关输出3", "开关输出4", "阀门控制", "动作控制" };
            string[] vr = { "0", "1", "2", "3", "4", "5", "9", "81" };
            for (int i = 0; i < 8; i++)
            {
                int col = i / 4, row = i % 4;
                double lx = (col == 0) ? 120 : 560;
                double y = 150 + row * 84;
                recs.Add(MakeText(lab[i], lx, y + 2, 150, 31.87, s++, id++));
                recs.Add(MakeValue(lx + 160, y + 6, 72, 22, vr[i], s++));
            }
            res = InsertPage(res, 0xD4E3D3, 0xD4ED99, recs, ref delta);
        }
        // 002 extra: BMS温度4 + 气体传感器1~4 (original gauge widgets kept, addresses remapped)
        {
            var recs = new List<List<byte>>(); int s = 1, id = 1;
            string[] lab = { "BMS温度4", "气体传感器1", "气体传感器2", "气体传感器3", "气体传感器4" };
            string[] vr = { "17", "56", "57", "58", "59" };
            for (int i = 0; i < 5; i++)
            {
                int col = i / 3, row = i % 3;
                double lx = (col == 0) ? 50 : 540;
                double y = 436 + row * 38;
                recs.Add(MakeText(lab[i], lx, y + 2, 150, 31.87, s++, id++));
                recs.Add(MakeValue(lx + 160, y + 6, 72, 22, vr[i], s++));
            }
            res = InsertPage(res, 0xD4ED99, 0xD58277, recs, ref delta);
        }
        // 003
        {
            var recs = new List<List<byte>>(); int s = 1, id = 1;
            string[] lab = { "设备状态", "1级故障", "2级故障", "充电过快", "充电过慢", "预留" };
            string[] lr = { "18", "19", "20", "79", "80", "21" };
            for (int i = 0; i < 6; i++)
            {
                double y = 150 + i * 66;
                recs.Add(MakeText(lab[i], 90, y + 8, 140, 31.87, s++, id++));
                recs.Add(MakeLamp(240, y, lr[i], s++, id++));
            }
            string[] lab2 = { "1级故障代码", "2级故障代码", "电池输出断路位码", "过温序号位码" };
            string[] vr = { "19", "20", "77", "78" };
            for (int i = 0; i < 4; i++)
            {
                double y = 160 + i * 78;
                recs.Add(MakeText(lab2[i], 560, y + 4, 175, 31.87, s++, id++));
                recs.Add(MakeValue(750, y + 6, 72, 22, vr[i], s++));
            }
            res = InsertPage(res, 0xD58277, 0xD58C37, recs, ref delta);
        }
        // 004
        res = RemoveTable004(res);
        delta = res.Length - D.Length;
        // 006 wider spacing
        {
            var recs = new List<List<byte>>(); int s = 1, id = 1;
            string[] lab = { "读取温度1", "读取温度2", "读取温度3", "读取温度4", "BMS温度1", "BMS温度2", "BMS温度3", "BMS温度4",
                             "电池总电压", "电池总电流", "气体传感器1", "气体传感器2", "气体传感器3", "气体传感器4", "设备状态", "1级故障代码" };
            string[] vr = { "10", "11", "12", "13", "14", "15", "16", "17", "22", "39", "56", "57", "58", "59", "18", "19" };
            for (int i = 0; i < 16; i++)
            {
                int col = i / 8, row = i % 8;
                double lx = (col == 0) ? 45 : 540;
                double y = 98 + row * 60;
                recs.Add(MakeText(lab[i], lx, y + 4, 170, 31.87, s++, id++));
                recs.Add(MakeValue(lx + 185, y + 6, 72, 22, vr[i], s++));
            }
            res = InsertPage(res, 0xD5ADD5, 0xD5B79D, recs, ref delta);
        }
        // 007 title + ranges
        {
            var recs = new List<List<byte>>(); int s = 1, id = 1;
            recs.Add(MakeText("实时趋势曲线", 40, 108, 240, 31.87, s++, id++));
            string[] rl = { "总电压量程 0~1000V", "总电流量程 -1000~1000A", "BMS温度1量程 -40~150℃", "BMS温度2量程 -40~150℃" };
            for (int i = 0; i < 4; i++)
            {
                recs.Add(MakeText(rl[i], 30 + i * 240, 520, 230, 31.87, s++, id++));
            }
            res = InsertPage(res, 0xD5B79D, 0xD5DDAF, recs, ref delta);
        }
        // 014 gateway overview top-left (inserted in front of original records so it stays on top)
        {
            var recs = new List<List<byte>>(); int s = 1, id = 1;
            string[] lab = { "电池总电压", "电池总电流", "设备状态", "BMS温度1", "BMS温度2", "BMS温度3", "BMS温度4", "1级故障代码", "2级故障代码" };
            string[] vr = { "22", "39", "18", "14", "15", "16", "17", "19", "20" };
            for (int i = 0; i < 9; i++)
            {
                int col = i % 3, row = i / 3;
                double lx = 30 + col * 205;
                double y = 96 + row * 44;
                recs.Add(MakeText(lab[i], lx, y + 2, 118, 31.87, s++, id++));
                recs.Add(MakeValue(lx + 124, y + 6, 72, 22, vr[i], s++));
            }
            res = InsertPage(res, 0xD5DDAF, 0xD6D275, recs, ref delta);
        }
        return res;
    }

    static byte[] AddPage16v2(byte[] res)
    {
        int delta = res.Length - D.Length;
        var recs = new List<List<byte>>(); int s = 1, id = 1;
        string[][] cols = new string[][] {
            new string[] { "总电压:22", "总电流:39", "单体1:23", "单体2:24", "单体3:25", "单体4:26" },
            new string[] { "单体5:27", "单体6:28", "单体7:29", "单体8:30", "单体9:31", "单体10:32" },
            new string[] { "单体11:33", "单体12:34", "单体13:35", "单体14:36", "单体15:37", "单体16:38" },
            new string[] { "气体1:56", "气体2:57", "气体3:58", "气体4:59" }
        };
        double[] cx = { 30, 275, 520, 765 };
        for (int c = 0; c < 4; c++)
        {
            for (int r = 0; r < cols[c].Length; r++)
            {
                string[] p = cols[c][r].Split(':');
                double y = 160 + r * 62;
                recs.Add(MakeText(p[0], cx[c], y + 2, 68, 31.87, s++, id++));
                recs.Add(MakeValue(cx[c] + 72, y + 7, 72, 22, p[1], s++));
            }
        }
        res = InsertPage(res, 0xDE4A04, 0xDE52F4, recs, ref delta);
        return res;
    }

    static double GetDbl(byte[] b, int off)
    {
        ulong u = 0;
        for (int i = 0; i < 8; i++) u = (u << 8) | b[off + i];
        return BitConverter.Int64BitsToDouble((long)u);
    }
    static void SetDbl(byte[] b, int off, double v)
    {
        ulong u = (ulong)BitConverter.DoubleToInt64Bits(v);
        for (int i = 0; i < 8; i++) b[off + i] = (byte)(u >> (56 - i * 8));
    }

    // The original 004 记录表 widget (type 0x47) sits at canvas (0,0)-(978,307), covering the page title bar.
    // Move it down below the title bar: new bbox (23,76)-(1001.67,383.17) so the lower strip is free for gateway fault widgets.
    static byte[] MoveTable004(byte[] res)
    {
        byte[] pat = { 1, 0, 0, 0, 0x47, 0, 0, 0, 0x18, 0, 1, 0, 0x0F };
        int pos = -1;
        for (int i = 0xD70000; i + pat.Length < res.Length; i++)
        {
            if (res[i] != 1) continue;
            bool ok = true;
            for (int k = 0; k < pat.Length; k++) if (res[i + k] != pat[k]) { ok = false; break; }
            if (ok) { if (pos >= 0) throw new Exception("table 0x47 not unique"); pos = i; }
        }
        if (pos < 0) throw new Exception("table 0x47 not found");
        double x1 = GetDbl(res, pos + 13), y1 = GetDbl(res, pos + 21), x2 = GetDbl(res, pos + 29), y2 = GetDbl(res, pos + 37);
        Console.WriteLine("table004 @0x" + pos.ToString("X") + " old=" + x1 + "," + y1 + "," + x2 + "," + y2);
        if (Math.Abs(x1 - 0.505) > 0.01 || Math.Abs(y1 - 0.503) > 0.01) throw new Exception("table004 bbox unexpected");
        SetDbl(res, pos + 13, 23.505); SetDbl(res, pos + 21, 76.503); SetDbl(res, pos + 29, 1001.172); SetDbl(res, pos + 37, 382.669);
        Console.WriteLine("table004 moved to (23,76)-(1001.67,383.17)");
        return res;
    }

    // Append new widget records at the END of a page's record list (drawn on top of existing widgets).
    static byte[] InsertPageEnd(byte[] res, int regStart, int regEnd, List<List<byte>> recs, ref int delta)
    {
        int hit = -1, origCnt = 0;
        for (int i = regStart; i < regEnd - 40; i++)
        {
            bool ok = true;
            for (int k = 0; k < Sep.Length; k++) if (D[i + k] != Sep[k]) { ok = false; break; }
            if (!ok) continue;
            int c = (D[i + 19] << 24) | (D[i + 20] << 16) | (D[i + 21] << 8) | D[i + 22];
            if (c >= 1 && c <= 64 && D[i + 23] == 1 && D[i + 24] == 0 && D[i + 25] == 0 && D[i + 26] == 0) { hit = i; origCnt = c; break; }
        }
        if (hit < 0) throw new Exception("sep not found in 0x" + regStart.ToString("X"));
        int cntPos = hit + 19 + delta;
        int endPos = regEnd + delta;
        bool okEnd = res[endPos] == 0x07;
        Console.WriteLine("InsertPageEnd reg=0x" + regStart.ToString("X") + " cntPos=0x" + cntPos.ToString("X") + " endPos=0x" + endPos.ToString("X") + " endOk=" + okEnd + " recs=" + recs.Count + " origCnt=" + origCnt);
        if (!okEnd) throw new Exception("end marker check failed");
        int total = origCnt + recs.Count;
        var ms = new MemoryStream();
        ms.Write(res, 0, cntPos);
        ms.WriteByte((byte)(total >> 24)); ms.WriteByte((byte)(total >> 16)); ms.WriteByte((byte)(total >> 8)); ms.WriteByte((byte)total);
        ms.Write(res, cntPos + 4, endPos - cntPos - 4);
        foreach (var r in recs) { var arr = r.ToArray(); ms.Write(arr, 0, arr.Length); }
        ms.Write(res, endPos, res.Length - endPos);
        byte[] outb = ms.ToArray();
        delta += outb.Length - res.Length;
        return outb;
    }

    static byte[] AddPage16(byte[] res)
    {
        int delta = res.Length - D.Length;
        // ---- 016 BMS 综合详情 (0xDE4A04..0xDE52F4) ----
        {
            var recs = new List<List<byte>>(); int s = 1, id = 1;
            recs.Add(MakeText("电池总电压", 50, 122, 120, 31.87, s++, id++));
            recs.Add(MakeValue(180, 126, 72, 22, "22", s++));
            recs.Add(MakeText("电池总电流", 380, 122, 120, 31.87, s++, id++));
            recs.Add(MakeValue(510, 126, 72, 22, "39", s++));
            for (int i = 0; i < 16; i++)
            {
                int col = i % 4, row = i / 4;
                double lx = 40 + col * 240;
                double y = 178 + row * 64;
                recs.Add(MakeText("单体" + (i + 1), lx, y + 2, 66, 31.87, s++, id++));
                recs.Add(MakeValue(lx + 70, y + 7, 72, 22, (23 + i).ToString(), s++));
            }
            for (int i = 0; i < 4; i++)
            {
                double lx = 40 + i * 240;
                double y = 446;
                recs.Add(MakeText("气体" + (i + 1), lx, y + 2, 66, 31.87, s++, id++));
                recs.Add(MakeValue(lx + 70, y + 7, 72, 22, (56 + i).ToString(), s++));
            }
            res = InsertPage(res, 0xDE4A04, 0xDE52F4, recs, ref delta);
        }
        return res;
    }

    static byte[] Concat(params byte[][] parts)
    {
        var m = new MemoryStream();
        foreach (var p in parts) m.Write(p, 0, p.Length);
        return m.ToArray();
    }

    // Modbus variable-reference block, byte layout cloned from the original 0x3F widget's 4x9 binding.
    static List<byte> MdbRef(string reg)
    {
        var r = new List<byte>();
        byte[] fp = Pattern("[Modbus_RTU_TCPIP_LAN1_1]4x" + reg);
        r.AddRange(fp); r.AddRange(fp);
        r.Add(1); r.Add(1); r.Add(0);
        r.AddRange(Pattern(reg));
        r.AddRange(Pattern("4x"));
        r.Add(1); r.Add(0); r.Add(0); r.Add(0); r.Add(2);
        r.AddRange(Pattern("Modbus_RTU_TCPIP_LAN1"));
        r.AddRange(Pattern("Modbus_RTU_TCPIP_LAN1_1"));
        r.AddRange(new byte[] { 0, 0, 0, 3, 0, 0, 0, 0, 0, 0, 0 });
        return r;
    }

    // Rebind the 4 trend pens on page 007 (趋势曲线) to gateway words: 4x22 电压 / 4x39 电流 / 4x14 温度1 / 4x15 温度2.
    static byte[] RebindTrend(byte[] res)
    {
        byte[] anchor = Concat(Pattern("无"), new byte[] { 1, 0xFF, 0xFF, 0xFF, 0xFF }, new byte[15]);
        byte[] lw = Concat(Pattern("LW0"), Pattern("LW0"), new byte[] { 0, 1, 0 }, Pattern("0"), Pattern("LW"), new byte[] { 1, 0, 0, 0, 1 }, Pattern("Local HMI"));
        int apos = -1, from = 0;
        while (true)
        {
            int a = FindBytes(res, anchor, from);
            if (a < 0) break;
            int t = FindBytes(res, lw, a + 0x20, Math.Min(res.Length, a + 0x100));
            if (t > 0) { apos = a; break; }
            from = a + 1;
        }
        if (apos < 0) throw new Exception("trend anchor not found");
        Console.WriteLine("trend anchor at 0x" + apos.ToString("X"));
        string[] regs = { "22", "39", "14", "15" };
        var occs = new List<int>();
        int p = apos + 0x20;
        while (occs.Count < 8)
        {
            int i = FindBytes(res, lw, p);
            if (i < 0) throw new Exception("lw ref not found after 0x" + p.ToString("X"));
            occs.Add(i); p = i + lw.Length;
        }
        var ms = new MemoryStream();
        int prev = 0;
        for (int k = 0; k < 8; k++)
        {
            ms.Write(res, prev, occs[k] - prev);
            var nr = MdbRef(regs[k / 2]);
            var arr = nr.ToArray();
            ms.Write(arr, 0, arr.Length);
            prev = occs[k] + lw.Length + 10;
            Console.WriteLine("pen" + (k / 2 + 1) + " ref" + (k % 2 + 1) + " @0x" + occs[k].ToString("X") + " -> 4x" + regs[k / 2]);
        }
        ms.Write(res, prev, res.Length - prev);
        return ms.ToArray();
    }

    // Replace a page's whole record list (remove all original controls, keep page header / background card) with new records.
    static byte[] ClearPage(byte[] res, int baseCntPos, int baseEndPos, string tag, List<List<byte>> recs, ref int delta)
    {
        int cntPos = baseCntPos + delta;
        int endPos = baseEndPos + delta;
        int oldCnt = (res[cntPos] << 24) | (res[cntPos + 1] << 16) | (res[cntPos + 2] << 8) | res[cntPos + 3];
        bool ok = res[cntPos + 4] == 1 && res[cntPos + 5] == 0 && res[cntPos + 6] == 0 && res[cntPos + 7] == 0;
        Console.WriteLine("ClearPage " + tag + " cntPos=0x" + cntPos.ToString("X") + " endPos=0x" + endPos.ToString("X") + " oldCnt=" + oldCnt + " newRecs=" + recs.Count + " ok=" + ok);
        if (!ok) throw new Exception("ClearPage check failed on " + tag);
        var ms = new MemoryStream();
        ms.Write(res, 0, cntPos);
        int total = recs.Count;
        ms.WriteByte((byte)(total >> 24)); ms.WriteByte((byte)(total >> 16)); ms.WriteByte((byte)(total >> 8)); ms.WriteByte((byte)total);
        for (int i = 0; i < recs.Count; i++)
        {
            var arr = recs[i].ToArray();
            if (i == 0) ms.Write(arr, 9, arr.Length - 9); else ms.Write(arr, 0, arr.Length);
        }
        ms.Write(res, endPos, res.Length - endPos);
        byte[] outb = ms.ToArray();
        delta += outb.Length - res.Length;
        return outb;
    }

    // gw7: clear & rebuild 002/003/004/006/016 in one unified style; 007 kept (trend pens rebound later); 015 cells added later; 014 untouched.
    static byte[] RebuildPages(byte[] res)
    {
        int delta = res.Length - D.Length;
        // ---- 002 仪表可视化 ----
        {
            var recs = new List<List<byte>>(); int s = 1, id = 1;
            string[] lab = { "电池总电压", "电池总电流", "BMS温度1", "BMS温度2", "BMS温度3", "BMS温度4" };
            string[] vr = { "22", "39", "14", "15", "16", "17" };
            for (int i = 0; i < 6; i++)
            {
                int col = i / 3, row = i % 3;
                double lx = (col == 0) ? 170 : 560;
                double y = 170 + row * 92;
                recs.Add(MakeText(lab[i], lx, y + 2, 160, 31.87, s++, id++));
                recs.Add(MakeValue(lx + 175, y + 6, 72, 22, vr[i], s++));
            }
            res = ClearPage(res, 0xD4F04B, 0xD58277, "002", recs, ref delta);
        }
        // ---- 003 报警汇总 ----
        {
            var recs = new List<List<byte>>(); int s = 1, id = 1;
            string[] lab = { "设备状态", "1级故障", "2级故障", "充电过快", "充电过慢", "预留" };
            string[] lr = { "18", "19", "20", "79", "80", "21" };
            for (int i = 0; i < 6; i++)
            {
                double y = 150 + i * 66;
                recs.Add(MakeText(lab[i], 90, y + 8, 140, 31.87, s++, id++));
                recs.Add(MakeLamp(240, y, lr[i], s++, id++));
            }
            string[] lab2 = { "1级故障代码", "2级故障代码", "电池输出断路位码", "过温序号位码" };
            string[] vr = { "19", "20", "77", "78" };
            for (int i = 0; i < 4; i++)
            {
                double y = 160 + i * 78;
                recs.Add(MakeText(lab2[i], 560, y + 4, 175, 31.87, s++, id++));
                recs.Add(MakeValue(750, y + 6, 72, 22, vr[i], s++));
            }
            res = ClearPage(res, 0xD584B0, 0xD58C37, "003", recs, ref delta);
        }
        // ---- 004 历史故障 ----
        {
            var recs = new List<List<byte>>(); int s = 1, id = 1;
            string[] lab = { "设备状态", "1级故障", "2级故障", "充电过快", "充电过慢" };
            string[] lr = { "18", "19", "20", "79", "80" };
            for (int i = 0; i < 5; i++)
            {
                double y = 155 + i * 70;
                recs.Add(MakeText(lab[i], 90, y + 8, 140, 31.87, s++, id++));
                recs.Add(MakeLamp(240, y, lr[i], s++, id++));
            }
            string[] lab2 = { "1级故障代码", "2级故障代码", "电池输出断路位码", "过温序号位码" };
            string[] vr = { "19", "20", "77", "78" };
            for (int i = 0; i < 4; i++)
            {
                double y = 165 + i * 82;
                recs.Add(MakeText(lab2[i], 560, y + 4, 175, 31.87, s++, id++));
                recs.Add(MakeValue(750, y + 6, 72, 22, vr[i], s++));
            }
            res = ClearPage(res, 0xD58E74, 0xD5ADD5, "004", recs, ref delta);
        }
        // ---- 006 实时数据列表 ----
        {
            var recs = new List<List<byte>>(); int s = 1, id = 1;
            string[] lab = { "读取温度1", "读取温度2", "读取温度3", "读取温度4", "BMS温度1", "BMS温度2", "BMS温度3", "BMS温度4",
                             "电池总电压", "电池总电流", "气体传感器1", "气体传感器2", "气体传感器3", "气体传感器4", "设备状态", "1级故障代码" };
            string[] vr = { "10", "11", "12", "13", "14", "15", "16", "17", "22", "39", "56", "57", "58", "59", "18", "19" };
            for (int i = 0; i < 16; i++)
            {
                int col = i / 8, row = i % 8;
                double lx = (col == 0) ? 60 : 530;
                double y = 118 + row * 55;
                recs.Add(MakeText(lab[i], lx, y + 4, 170, 31.87, s++, id++));
                recs.Add(MakeValue(lx + 180, y + 6, 72, 22, vr[i], s++));
            }
            res = ClearPage(res, 0xD5B016, 0xD5B79D, "006", recs, ref delta);
        }
        return res;
    }

    // 016 BMS 综合详情 rebuilt after 015 cells (offset ordering for delta accounting)
    static byte[] Rebuild016(byte[] res)
    {
        int delta = res.Length - D.Length;
        var recs = new List<List<byte>>(); int s = 1, id = 1;
        recs.Add(MakeText("电池总电压", 50, 122, 120, 31.87, s++, id++));
        recs.Add(MakeValue(180, 126, 72, 22, "22", s++));
        recs.Add(MakeText("电池总电流", 380, 122, 120, 31.87, s++, id++));
        recs.Add(MakeValue(510, 126, 72, 22, "39", s++));
        for (int i = 0; i < 16; i++)
        {
            int col = i % 4, row = i / 4;
            double lx = 40 + col * 240;
            double y = 178 + row * 64;
            recs.Add(MakeText("单体" + (i + 1), lx, y + 2, 66, 31.87, s++, id++));
            recs.Add(MakeValue(lx + 70, y + 7, 72, 22, (23 + i).ToString(), s++));
        }
        for (int i = 0; i < 4; i++)
        {
            double lx = 40 + i * 240;
            double y = 446;
            recs.Add(MakeText("气体" + (i + 1), lx, y + 2, 66, 31.87, s++, id++));
            recs.Add(MakeValue(lx + 70, y + 7, 72, 22, (56 + i).ToString(), s++));
        }
        res = ClearPage(res, 0xDE4B6D, 0xDE52F4, "016", recs, ref delta);
        return res;
    }

    static void Main(string[] a)
    {
        D = File.ReadAllBytes(a[0]);
        string dst = a[1], mode = a[2];
        if (mode == "final")
        {
            var recs = new List<List<byte>>();
            int seq = 1;
            // ---- Card1: 12 buttons ----
            string[] btn = { "启动", "停止", "复位", "急停", "消音", "自动", "充电", "放电", "并网", "离网", "参数设置", "历史记录" };
            string[] btnReg = { "20", "21", "22", "23", "24", "25", "26", "27", "28", "29", "12", "13" };
            for (int i = 0; i < 12; i++)
            {
                double y = Math.Round((double)(130 + i * 35.3333 + 1.56), 2);
                var t = MakeText(btn[i], 52, Math.Round((double)(y - 1.2), 2), 180, 31.87, seq++, i + 1);
                recs.Add(t);
                var sw = MakeSwitch(238, y, btnReg[i], seq++, 0, true, false);
                recs.Add(sw);
            }
            // ---- Card2: 9 lamps ----
            string[] lamp = { "运行", "故障", "报警", "通信", "电源", "均衡", "SOC", "温度告警", "模式" };
            if (a.Length > 3) lamp = new string[] { "运行", "故障", "报警", "通信", "电源", "均衡", "SOC告警", "温度告警", "模式指示" };
            string[] lampReg = { "40", "41", "42", "43", "44", "45", "46", "47", "48" };
            for (int idx = 0; idx < 9; idx++)
            {
                int c = idx % 3, r = idx / 3;
                double cx = 370 + c * 94.6667 + 47.3333;
                double lx = Math.Round((double)(cx - 20), 2);
                double ly = Math.Round((double)(130 + r * 142 + 26), 2);
                var L = MakeLamp(lx, ly, lampReg[idx], seq++, 25 + idx);
                recs.Add(L);
                double tw = EstW(lamp[idx]);
                var T = MakeText(lamp[idx], Math.Round((double)(cx - tw / 2), 2), Math.Round((double)(ly + 46), 2), tw + 10, 31.87, seq++, 34 + idx);
                recs.Add(T);
            }
            int nobj = recs.Count;
            var ms = new MemoryStream();
            ms.Write(D, 0, 0xD41189);
            // object count (BE int32 at 0xD41189..0xD4118C)
            ms.WriteByte((byte)(nobj >> 24)); ms.WriteByte((byte)(nobj >> 16)); ms.WriteByte((byte)(nobj >> 8)); ms.WriteByte((byte)nobj);
            bool firstRec = true;
            foreach (var r in recs)
            {
                var arr = r.ToArray();
                if (firstRec) { ms.Write(arr, 9, arr.Length - 9); firstRec = false; } // first record has no 9-byte prefix (like original head record)
                else ms.Write(arr, 0, arr.Length);
            }
            var tail = new byte[D.Length - 0xD4E3D3];
            Array.Copy(D, 0xD4E3D3, tail, 0, tail.Length);
            // patch page-end marker seq (07 + double) to next free id
            ulong uv = (ulong)BitConverter.DoubleToInt64Bits(43.0);
            for (int i = 0; i < 8; i++) tail[1 + i] = (byte)(uv >> (56 - i * 8));
            ms.Write(tail, 0, tail.Length);
            File.WriteAllBytes(dst, ms.ToArray());
            Console.WriteLine("final written " + dst + " size=" + ms.Length + " nobj=" + nobj + " seqEnd=" + (seq - 1));
        }
        else if (mode == "gw" || mode == "gw2" || mode == "gw3" || mode == "gw4" || mode == "gw5" || mode == "gw6" || mode == "gw7" || mode == "gw8" || mode == "gw9")
        {
            var recs = new List<List<byte>>();
            int seq = 1;
            // ---- Card1: 7 buttons (gateway regs: 1,2,3,4,5,9,81) ----
            string[] btn = { "开关输出全开", "开关输出1", "开关输出2", "开关输出3", "开关输出4", "阀门控制", "动作控制" };
            string[] btnReg = { "1", "2", "3", "4", "5", "9", "81" };
            for (int i = 0; i < 7; i++)
            {
                double y = Math.Round((double)(130 + i * 60.571 + 14.18), 2);
                var t = MakeText(btn[i], 52, Math.Round((double)(y - 1.2), 2), 180, 31.87, seq++, i + 1);
                recs.Add(t);
                var sw = MakeSwitch(238, y, btnReg[i], seq++, 0, true, false);
                recs.Add(sw);
            }
            // ---- Card2: 9 lamps in rows (gateway regs: 6,7,8,18,19,20,79,80,21) ----
            string[] lamp = { "开关输出状态", "开关输入状态", "阀门状态", "设备状态", "1级故障", "2级故障", "充电过快", "充电过慢", "预留" };
            string[] lampReg = { "6", "7", "8", "18", "19", "20", "79", "80", "21" };
            for (int idx = 0; idx < 9; idx++)
            {
                double ly = Math.Round((double)(130 + idx * 47.3333 + 3.67), 2);
                var L = MakeLamp(584, ly, lampReg[idx], seq++, 25 + idx);
                recs.Add(L);
                var T = MakeText(lamp[idx], 386, Math.Round((double)(130 + idx * 47.3333 + 7.73), 2), 170, 31.87, seq++, 34 + idx);
                recs.Add(T);
            }
            int nobj = recs.Count;
            var ms = new MemoryStream();
            ms.Write(D, 0, 0xD41189);
            ms.WriteByte((byte)(nobj >> 24)); ms.WriteByte((byte)(nobj >> 16)); ms.WriteByte((byte)(nobj >> 8)); ms.WriteByte((byte)nobj);
            bool firstRec = true;
            foreach (var r in recs)
            {
                var arr = r.ToArray();
                if (firstRec) { ms.Write(arr, 9, arr.Length - 9); firstRec = false; }
                else ms.Write(arr, 0, arr.Length);
            }
            var tail = new byte[D.Length - 0xD4E3D3];
            Array.Copy(D, 0xD4E3D3, tail, 0, tail.Length);
            ulong uv = (ulong)BitConverter.DoubleToInt64Bits(33.0);
            for (int i = 0; i < 8; i++) tail[1 + i] = (byte)(uv >> (56 - i * 8));
            ms.Write(tail, 0, tail.Length);
            byte[] res = ms.ToArray();
            // ---- remap other pages' existing Modbus bindings to gateway registers (same digit length) ----
            string[,] maps = { { "40", "22" }, { "41", "39" }, { "42", "14" }, { "43", "15" }, { "44", "16" }, { "76", "19" } };
            for (int m = 0; m < maps.GetLength(0); m++)
            {
                string o = maps[m, 0], n = maps[m, 1];
                string fullO = "[Modbus_RTU_TCPIP_LAN1_1]4x" + o, fullN = "[Modbus_RTU_TCPIP_LAN1_1]4x" + n;
                byte[] pfO = Pattern(fullO), pfN = Pattern(fullN), psO = Pattern(o), psN = Pattern(n);
                int pos = 0, cntHit = 0;
                while (true)
                {
                    int idx = FindBytes(res, pfO, pos);
                    if (idx < 0) break;
                    for (int k = 0; k < pfN.Length; k++) res[idx + k] = pfN[k];
                    int sIdx = FindBytes(res, psO, idx, Math.Min(res.Length, idx + 0x200));
                    if (sIdx >= 0) for (int k = 0; k < psN.Length; k++) res[sIdx + k] = psN[k];
                    pos = idx + pfO.Length; cntHit++;
                }
                Console.WriteLine("remap " + o + "->" + n + " full=" + cntHit);
            }
            if (mode == "gw2") res = AddCells(res, D);
            if (mode == "gw3") { res = AddPages(res); res = AddCells(res, D); res = AddPage16(res); }
            if (mode == "gw4" || mode == "gw5" || mode == "gw6") { res = AddPages(res); res = AddCells(res, D); res = RebindTrend(res); res = AddPage16(res); }
            if (mode == "gw7") { res = RebuildPages(res); res = AddCells(res, D); res = RebindTrend(res); res = Rebuild016(res); }
            if (mode == "gw8") { try { res = AddPages8(res); res = AddCells(res, D); res = RebindTrend(res); res = AddPage16(res); } catch (Exception ex) { Console.WriteLine("GW8 ERR: " + ex.Message); Console.Out.Flush(); return; } }
            if (mode == "gw9") { try { res = AddPages9(res); res = AddCells(res, D); res = RebindTrend(res); res = AddPage16v2(res); } catch (Exception ex) { Console.WriteLine("GW9 ERR: " + ex.Message); Console.Out.Flush(); return; } }
            File.WriteAllBytes(dst, res);
            Console.WriteLine("gw written " + dst + " size=" + res.Length + " nobj=" + nobj + " seqEnd=" + (seq - 1));
        }
        else if (mode == "pb")
        {
            int off = Convert.ToInt32(a[3], 16);
            byte val = Convert.ToByte(a[4], 16);
            var c = (byte[])D.Clone();
            c[off] = val;
            File.WriteAllBytes(dst, c);
            Console.WriteLine("pb written " + dst + " off=" + a[3] + " val=" + a[4]);
        }
        else if (mode == "diag2" || mode == "diag3")
        {
            // remove T1 (0xD424A9..0xD4296F) from page1; diag2: count=25, diag3: count stays 26
            int cnt = (mode == "diag2") ? 25 : 26;
            var ms = new MemoryStream();
            ms.Write(D, 0, 0xD41189);
            ms.WriteByte(0); ms.WriteByte(0); ms.WriteByte(0); ms.WriteByte((byte)cnt);
            ms.Write(D, 0xD4118D, 0xD424A9 - 0xD4118D);
            ms.Write(D, 0xD4296F, 0xD4E3D3 - 0xD4296F);
            ms.Write(D, 0xD4E3D3, D.Length - 0xD4E3D3);
            File.WriteAllBytes(dst, ms.ToArray());
            Console.WriteLine(mode + " written " + dst + " cnt=" + cnt);
        }
        else if (mode == "diag9")
        {
            // keep switch1 (original head record) + append our 3 clones; count=4
            var ms = new MemoryStream();
            ms.Write(D, 0, 0xD41189);
            ms.WriteByte(0); ms.WriteByte(0); ms.WriteByte(0); ms.WriteByte(4);
            ms.Write(D, 0xD4118D, 0xD41FD3 - 0xD4118D);
            var t = MakeText("启动", 52, 140, 180, 31.87, 1, 1);
            var sw = MakeSwitch(238, 140, "20", 2, 0, true, false);
            var lp = MakeLamp(500, 200, "40", 3, 25);
            ms.Write(t.ToArray(), 0, t.Count);
            ms.Write(sw.ToArray(), 0, sw.Count);
            ms.Write(lp.ToArray(), 0, lp.Count);
            var tail = new byte[D.Length - 0xD4E3D3];
            Array.Copy(D, 0xD4E3D3, tail, 0, tail.Length);
            ms.Write(tail, 0, tail.Length);
            File.WriteAllBytes(dst, ms.ToArray());
            Console.WriteLine("diag9 written " + dst);
        }
        else if (mode == "diag11")
        {
            // like diag4 but strip the 9-byte prefix of the first clone (mimic original head record)
            var ms = new MemoryStream();
            ms.Write(D, 0, 0xD41189);
            ms.WriteByte(0); ms.WriteByte(0); ms.WriteByte(0); ms.WriteByte(3);
            var t = MakeText("启动", 52, 140, 180, 31.87, 1, 1);
            var sw = MakeSwitch(238, 140, "20", 2, 0, true, false);
            var lp = MakeLamp(500, 200, "40", 3, 25);
            var tb = t.ToArray();
            ms.Write(tb, 9, tb.Length - 9);
            ms.Write(sw.ToArray(), 0, sw.Count);
            ms.Write(lp.ToArray(), 0, lp.Count);
            var tail = new byte[D.Length - 0xD4E3D3];
            Array.Copy(D, 0xD4E3D3, tail, 0, tail.Length);
            ms.Write(tail, 0, tail.Length);
            File.WriteAllBytes(dst, ms.ToArray());
            Console.WriteLine("diag11 written " + dst);
        }
        else if (mode == "diag4")
        {
            // minimal: count=3: text + switch + lamp
            var ms = new MemoryStream();
            ms.Write(D, 0, 0xD41189);
            ms.WriteByte(0); ms.WriteByte(0); ms.WriteByte(0); ms.WriteByte(3);
            var t = MakeText("启动", 52, 140, 180, 31.87, 1, 1);
            var sw = MakeSwitch(238, 140, "20", 2, 0, true, false);
            var lp = MakeLamp(500, 200, "40", 3, 25);
            ms.Write(t.ToArray(), 0, t.Count);
            ms.Write(sw.ToArray(), 0, sw.Count);
            ms.Write(lp.ToArray(), 0, lp.Count);
            var tail = new byte[D.Length - 0xD4E3D3];
            Array.Copy(D, 0xD4E3D3, tail, 0, tail.Length);
            ms.Write(tail, 0, tail.Length);
            File.WriteAllBytes(dst, ms.ToArray());
            Console.WriteLine("diag4 written " + dst);
        }
        else if (mode == "t2")
        {
            // clone lamp at (760,470) addr 10.0, inserted after lamp D
            var rec = MakeLamp(760, 470, "10", 50, 50);
            var ms = new MemoryStream();
            ms.Write(D, 0, 0xD4A491);
            ms.Write(rec.ToArray(), 0, rec.Count);
            ms.Write(D, 0xD4A491, D.Length - 0xD4A491);
            File.WriteAllBytes(dst, ms.ToArray());
            Console.WriteLine("t2 written " + dst + " rec=" + rec.Count);
        }
        else if (mode == "t3")
        {
            // clone text "启动" at (60,140,120,30), plus lamp
            var ms = new MemoryStream();
            ms.Write(D, 0, 0xD4A491);
            var lamp = MakeLamp(760, 470, "10", 50, 50);
            ms.Write(lamp.ToArray(), 0, lamp.Count);
            var t = MakeText("启动", 60, 140, 120, 30, 51, 51);
            ms.Write(t.ToArray(), 0, t.Count);
            ms.Write(D, 0xD4A491, D.Length - 0xD4A491);
            File.WriteAllBytes(dst, ms.ToArray());
            Console.WriteLine("t3 written " + dst + " lamp=" + lamp.Count + " text=" + t.Count);
        }
        else if (mode == "t5")
        {
            // text clone visibility test in 实时温度 card
            var ms = new MemoryStream();
            ms.Write(D, 0, 0xD4A491);
            var t1 = MakeText("启动", 700, 170, 120, 32, 51, 51);
            var t2 = MakeText("SOC告警", 700, 230, 160, 32, 52, 52);
            var t3 = MakeText("参数设置", 700, 290, 160, 32, 53, 53);
            ms.Write(t1.ToArray(), 0, t1.Count);
            ms.Write(t2.ToArray(), 0, t2.Count);
            ms.Write(t3.ToArray(), 0, t3.Count);
            ms.Write(D, 0xD4A491, D.Length - 0xD4A491);
            File.WriteAllBytes(dst, ms.ToArray());
            Console.WriteLine("t5 written " + dst);
        }
        else if (mode == "t4")
        {
            // switch clone test
            var ms = new MemoryStream();
            ms.Write(D, 0, 0xD4A491);
            var sw = MakeSwitch(250, 140, "12", 52, 52, true, true);
            ms.Write(sw.ToArray(), 0, sw.Count);
            ms.Write(D, 0xD4A491, D.Length - 0xD4A491);
            File.WriteAllBytes(dst, ms.ToArray());
            Console.WriteLine("t4 written " + dst + " switch=" + sw.Count);
        }
        else if (mode == "t6")
        {
            // switch clone: change seq + coords + address, keep id fields
            var ms = new MemoryStream();
            ms.Write(D, 0, 0xD4A491);
            var sw = MakeSwitch(500, 480, "12", 52, 0, true, false);
            ms.Write(sw.ToArray(), 0, sw.Count);
            ms.Write(D, 0xD4A491, D.Length - 0xD4A491);
            File.WriteAllBytes(dst, ms.ToArray());
            Console.WriteLine("t6 written " + dst);
        }
        else if (mode == "t7")
        {
            // switch clone: only coords + address (seq & ids kept)
            var ms = new MemoryStream();
            ms.Write(D, 0, 0xD4A491);
            var sw = MakeSwitch(250, 140, "12", 0, 0, false, false);
            ms.Write(sw.ToArray(), 0, sw.Count);
            ms.Write(D, 0xD4A491, D.Length - 0xD4A491);
            File.WriteAllBytes(dst, ms.ToArray());
            Console.WriteLine("t7 written " + dst);
        }
    }
}
