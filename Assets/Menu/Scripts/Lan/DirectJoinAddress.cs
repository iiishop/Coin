using System;
using System.Globalization;
using System.Net;

namespace Coin.Menu.Lan
{
    internal readonly struct DirectJoinAddress
    {
        private const string AddressError = "请输入有效的 IPv4 地址或主机名";

        internal readonly string Host;
        internal readonly IPAddress Ipv4;
        internal readonly ushort Port;

        private DirectJoinAddress(string host, IPAddress ipv4, ushort port)
        {
            Host = host;
            Ipv4 = ipv4;
            Port = port;
        }

        internal static bool TryParse(string input, out DirectJoinAddress address, out string error)
        {
            address = default;
            error = AddressError;
            string value = input?.Trim() ?? "";
            int separator = value.IndexOf(':');
            if (separator != value.LastIndexOf(':') || value.Contains('\0') || value.Contains('/') || value.Contains('\\'))
                return false;

            string host = separator < 0 ? value : value[..separator];
            if (host.Length == 0)
                return false;

            ushort port = LanProtocol.SessionPort;
            if (separator >= 0 && (!ushort.TryParse(value.AsSpan(separator + 1), NumberStyles.None,
                    CultureInfo.InvariantCulture, out port) || port == 0))
            {
                error = "端口必须是 1–65535 的整数";
                return false;
            }

            if (!JoinTarget.TryParseIpv4($"{host}:{port}", out var ipv4, out _) && !IsHostName(host))
                return false;

            address = new DirectJoinAddress(host, ipv4, port);
            error = null;
            return true;
        }

        private static bool IsHostName(string host)
        {
            string name = host.EndsWith(".", StringComparison.Ordinal) ? host[..^1] : host;
            if (name.Length > 253 || IPAddress.TryParse(host, out _))
                return false;

            bool hasNonDigit = false;
            foreach (string label in name.Split('.'))
            {
                if (label.Length is 0 or > 63 || label[0] == '-' || label[^1] == '-')
                    return false;
                foreach (char character in label)
                {
                    if (character is >= '0' and <= '9')
                        continue;
                    if (character is not (>= 'a' and <= 'z' or >= 'A' and <= 'Z' or '-'))
                        return false;
                    hasNonDigit = true;
                }
            }
            // Malformed dotted IPv4 literals must fail validation instead of starting DNS.
            return hasNonDigit;
        }
    }
}
