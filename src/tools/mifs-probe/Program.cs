using System.Management;
using System.Text;
using System.Text.Json;

// MIFS 固件接口独立探针：不经过桥接服务，直接调 root\WMI 读写硬件。
// 用途：验证「桥接声称写入成功」是否真的落到固件，以及探测固件接受的范围。
// 用法：
//   MifsProbe get 13                    单次读，结果打到 stdout
//   MifsProbe set 23 4 95               单次写（需要管理员）
//   MifsProbe batch 13,22,8             批量读
//   MifsProbe watch <cmdFile> <resFile> 常驻模式：读取命令文件，逐行执行并把 JSON 结果追加到结果文件
// 命令文件行格式：<id>|<op: get|set>|<fn>[|<payload 逗号分隔字节>]
namespace MifsProbe;

internal static class Program
{
    private const byte TypeGet = 250;
    private const byte TypeSet = 251;

    private static ManagementObject? _mi;

    private static ManagementObject Open()
    {
        if (_mi != null) return _mi;
        _mi = new ManagementObject("root\\WMI", "MICommonInterface.InstanceName='ACPI\\PNP0C14\\MIFS_0'", null);
        _mi.Get();
        return _mi;
    }

    private static byte[] Invoke(byte type, byte fn, byte[] payload)
    {
        var mi = Open();
        var input = new byte[32];
        input[1] = type;
        input[3] = fn;
        for (int i = 0; i < payload.Length && 4 + i < 32; i++) input[4 + i] = payload[i];
        var args = mi.GetMethodParameters("MiInterface");
        args["InData"] = input;
        var result = mi.InvokeMethod("MiInterface", args, null);
        return (byte[])result!["OutData"];
    }

    private static object ReadOne(int fn, byte[]? payload = null)
    {
        try
        {
            var o = Invoke(TypeGet, (byte)fn, payload ?? Array.Empty<byte>());
            return new
            {
                ok = true,
                fn,
                hex = Convert.ToHexString(o.AsSpan(0, Math.Min(8, o.Length))),
                b4 = o.Length > 4 ? o[4] : 0,
                b5 = o.Length > 5 ? o[5] : 0,
                b6 = o.Length > 6 ? o[6] : 0,
                b7 = o.Length > 7 ? o[7] : 0,
                u16 = o.Length > 5 ? o[4] | (o[5] << 8) : 0,
                fn13Cpu = fn == 13 && o.Length > 5 ? (o[5] << 8) + o[4] : 0,
                fn13Gpu = fn == 13 && o.Length > 7 ? (o[7] << 8) + o[6] : 0,
            };
        }
        catch (Exception ex)
        {
            return new { ok = false, fn, err = ex.Message };
        }
    }

    private static object WriteOne(int fn, byte[] payload)
    {
        try
        {
            var o = Invoke(TypeSet, (byte)fn, payload);
            return new
            {
                ok = true,
                fn,
                wrote = payload.Length > 0 ? payload[0] : 0,
                hex = Convert.ToHexString(o.AsSpan(0, Math.Min(8, o.Length))),
                b4 = o.Length > 4 ? o[4] : 0,
            };
        }
        catch (Exception ex)
        {
            return new { ok = false, fn, err = ex.Message };
        }
    }

    private static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.WriteLine("usage: get|set|batch|watch ...");
            return 2;
        }
        var opts = new JsonSerializerOptions { WriteIndented = false };

        try
        {
            switch (args[0])
            {
                case "get":
                {
                    var fn = int.Parse(args[1]);
                    Console.WriteLine(JsonSerializer.Serialize(ReadOne(fn), opts));
                    return 0;
                }
                case "set":
                {
                    var fn = int.Parse(args[1]);
                    var payload = args.Skip(2).Select(s => byte.Parse(s)).ToArray();
                    Console.WriteLine(JsonSerializer.Serialize(WriteOne(fn, payload), opts));
                    return 0;
                }
                case "batch":
                {
                    var fns = args[1].Split(',').Select(int.Parse);
                    var res = fns.ToDictionary(f => $"fn{f}", f => ReadOne(f));
                    Console.WriteLine(JsonSerializer.Serialize(res, opts));
                    return 0;
                }
                case "watch":
                {
                    var cmdFile = args[1];
                    var resFile = args[2];
                    var done = new HashSet<string>();
                    var sb = new StringBuilder();
                    while (true)
                    {
                        try
                        {
                            if (File.Exists(cmdFile))
                            {
                                foreach (var rawLine in File.ReadAllLines(cmdFile))
                                {
                                    var line = rawLine.Trim();
                                    if (line.Length == 0) continue;
                                    var parts = line.Split('|');
                                    var id = parts[0];
                                    if (done.Contains(id)) continue;
                                    if (id == "__quit__") { File.AppendAllText(resFile, "{\"id\":\"__quit__\"}\n", Encoding.UTF8); return 0; }
                                    done.Add(id);
                                    var op = parts.Length > 1 ? parts[1] : "get";
                                    var fn = int.Parse(parts[2]);
                                    var pl = parts.Length > 3 && parts[3].Length > 0
                                        ? parts[3].Split(',').Select(s => byte.Parse(s)).ToArray()
                                        : Array.Empty<byte>();
                                    object r;
                                    if (op == "set") r = WriteOne(fn, pl);
                                    else r = ReadOne(fn, pl);
                                    sb.AppendLine(JsonSerializer.Serialize(new { id, r }, opts));
                                    File.WriteAllText(resFile, sb.ToString(), Encoding.UTF8);
                                }
                            }
                        }
                        catch { /* 忽略单条命令异常，继续服务 */ }
                        Thread.Sleep(120);
                    }
                }
                default:
                    Console.WriteLine("unknown command");
                    return 2;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("FATAL: " + ex.Message);
            return 1;
        }
    }
}
