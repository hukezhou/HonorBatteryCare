using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Management.Infrastructure;
using Microsoft.Management.Infrastructure.Options;

namespace BatteryCare
{
    /// <summary>
    /// 通过 Windows ACPI WMI 接口读写荣耀/华为笔记本的充电阈值。
    /// 真实接口是 Microsoft WmiAcpi 的 OEM WMI 方法：
    ///   root\WMI:OemWMIMethod.InstanceName='ACPI\PNP0C14\HWMI_0'
    ///   OemWMIfun(u8Input) -> u8Output
    /// 写入：u8Input = [0x03, 0x10, 起充, 停充, 0...]
    /// 读取：u8Input = [0x03, 0x11, 0...]
    /// 返回：u8Output[0] 状态；读取时 u8Output[1]=起充，u8Output[2]=停充。
    /// 该接口不依赖荣耀电脑管家的服务或 HNOs2Ec 驱动。
    /// </summary>
    public static class ChargeControl
    {
        private const string WmiNamespace = @"root\WMI";
        private const string ClassName = "OemWMIMethod";
        private const string InstanceName = @"ACPI\PNP0C14\HWMI_0";
        private const string MethodName = "OemWMIfun";
        private const int BufferSize = 64;

        private static readonly object SyncRoot = new object();
        private static Mutex _wmiMutex;

        public static Threshold Read()
        {
            byte[] input = new byte[BufferSize];
            input[0] = 0x03;
            input[1] = 0x11;

            byte[] output = Invoke(input);
            if (output == null || output.Length < 3)
                throw new InvalidOperationException("WMI 返回的数据长度不足（至少需要 3 字节）");
            if (output[0] != 0)
                throw new InvalidOperationException("固件返回错误状态：0x" + output[0].ToString("X2"));

            return new Threshold(output[1], output[2]);
        }

        public static void Set(int start, int stop)
        {
            if (start < 0 || start > 100)
                throw new ArgumentOutOfRangeException("start", "起充阈值必须在 0-100 之间");
            if (stop < 0 || stop > 100)
                throw new ArgumentOutOfRangeException("stop", "停充阈值必须在 0-100 之间");
            if (start >= stop)
                throw new ArgumentException("起充阈值必须小于停充阈值");

            byte[] input = new byte[BufferSize];
            input[0] = 0x03;
            input[1] = 0x10;
            input[2] = (byte)start;
            input[3] = (byte)stop;

            byte[] output = Invoke(input);
            if (output == null || output.Length < 1)
                throw new InvalidOperationException("WMI 返回的数据为空");
            if (output[0] != 0)
                throw new InvalidOperationException("固件返回错误状态：0x" + output[0].ToString("X2"));
        }

        internal static byte[] InvokeRaw(byte[] input)
        {
            return Invoke(input);
        }

        public static string GetDiagnosticInfo()
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                sb.AppendLine("WMI 命名空间：" + WmiNamespace);
                sb.AppendLine("目标实例：" + InstanceName);
                sb.AppendLine("目标方法：" + MethodName);
                using (CimSession session = CreateSession())
                {
                    int count = 0;
                    foreach (CimInstance instance in session.QueryInstances(WmiNamespace, "WQL", "SELECT * FROM " + ClassName))
                    {
                        count++;
                        object name = null;
                        object active = null;
                        try { name = instance.CimInstanceProperties["InstanceName"].Value; } catch { }
                        try { active = instance.CimInstanceProperties["Active"].Value; } catch { }
                        sb.AppendLine("实例[" + count + "]：InstanceName=" + (name ?? "<null>") + "，Active=" + (active ?? "<null>"));
                    }
                    sb.AppendLine("实例总数：" + count);
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine("枚举实例失败：" + DescribeException(ex));
            }
            return sb.ToString();
        }

        private static byte[] Invoke(byte[] input)
        {
            lock (SyncRoot)
            {
                bool acquired = false;
                try
                {
                    if (_wmiMutex == null)
                    {
                        try { _wmiMutex = new Mutex(false, "MutexWMI"); }
                        catch { _wmiMutex = null; }
                    }
                    if (_wmiMutex != null)
                    {
                        try { acquired = _wmiMutex.WaitOne(TimeSpan.FromSeconds(8)); }
                        catch (AbandonedMutexException) { acquired = true; }
                    }

                    using (CimSession session = CreateSession())
                    {
                        CimInstance target = null;
                        var errors = new List<string>();
                        try
                        {
                            foreach (CimInstance instance in session.QueryInstances(WmiNamespace, "WQL", "SELECT * FROM " + ClassName))
                            {
                                object name = null;
                                try { name = instance.CimInstanceProperties["InstanceName"].Value; } catch { }
                                if (string.Equals(Convert.ToString(name), InstanceName, StringComparison.OrdinalIgnoreCase))
                                {
                                    target = instance;
                                    break;
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            errors.Add("枚举实例：" + DescribeException(ex));
                        }

                        if (target == null)
                            throw new InvalidOperationException("未找到 OemWMIMethod 实例。" + string.Join(" | ", errors));

                        using (var inParams = new CimMethodParametersCollection())
                        {
                            // 注意：该固件方法只接受 u8Input。传入 u32Resrved 会报“无效参数”。
                            inParams.Add(CimMethodParameter.Create("u8Input", input, CimType.UInt8Array, CimFlags.In));
                            CimMethodResult result = session.InvokeMethod(target, MethodName, inParams);
                            using (result)
                            {
                                object ret = null;
                                try { ret = result.ReturnValue; } catch { }
                                if (ret != null)
                                {
                                    bool ok;
                                    try { ok = Convert.ToBoolean(ret); } catch { ok = true; }
                                    if (!ok)
                                        throw new InvalidOperationException("WMI 方法返回 ReturnValue=false");
                                }

                                object raw = null;
                                try { raw = result.OutParameters["u8Output"].Value; }
                                catch (Exception ex) { errors.Add("读取 u8Output：" + DescribeException(ex)); }

                                byte[] output = ToByteArray(raw);
                                if (output == null)
                                {
                                    var names = new List<string>();
                                    try
                                    {
                                        foreach (CimMethodParameter p in result.OutParameters)
                                            names.Add(p.Name + "=" + (p.Value ?? "<null>"));
                                    }
                                    catch { }
                                    throw new InvalidOperationException("WMI 结果中没有 u8Output。" + string.Join("，", names));
                                }
                                return output;
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (ex is InvalidOperationException) throw;
                    throw new InvalidOperationException("WMI 调用失败：" + DescribeException(ex), ex);
                }
                finally
                {
                    if (acquired && _wmiMutex != null)
                    {
                        try { _wmiMutex.ReleaseMutex(); } catch { }
                    }
                }
            }
        }

        private static CimSession CreateSession()
        {
            // 本地 DCOM 会话；WSMan 需要 WinRM，很多机器默认未启用。
            try
            {
                var options = new DComSessionOptions();
                return CimSession.Create("localhost", options);
            }
            catch
            {
                return CimSession.Create("localhost");
            }
        }

        private static byte[] ToByteArray(object value)
        {
            if (value == null) return null;
            byte[] bytes = value as byte[];
            if (bytes != null) return bytes;

            if (value is IEnumerable)
            {
                var list = new List<byte>();
                foreach (object o in (IEnumerable)value)
                {
                    try { list.Add(Convert.ToByte(o)); }
                    catch { return null; }
                }
                return list.ToArray();
            }
            return null;
        }

        private static string DescribeException(Exception ex)
        {
            var ce = ex as CimException;
            if (ce != null)
            {
                string detail = ce.Message;
                return detail + "（HRESULT=0x" + ce.NativeErrorCode.ToString("X").PadLeft(8, '0') + "）";
            }
            return ex.GetType().Name + "：" + ex.Message;
        }
    }
}
