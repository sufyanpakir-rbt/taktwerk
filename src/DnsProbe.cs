using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Taktwerk
{
    /// <summary>Measures how quickly a DNS server responds. Changes nothing.</summary>
    public static class DnsProbe
    {
        const string Host = "example.com";

        static byte[] Query(ushort id)
        {
            var q = new List<byte> { (byte)(id >> 8), (byte)id, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
            foreach (string label in Host.Split('.')) { q.Add((byte)label.Length); q.AddRange(Encoding.ASCII.GetBytes(label)); }
            q.AddRange(new byte[] { 0, 0, 1, 0, 1 });
            return q.ToArray();
        }

        /// <summary>Median value in milliseconds, null without a response.</summary>
        public static double? Measure(string server, int port = 53, int tries = 8, int timeout = 1000)
        {
            var times = new List<double>();
            int lost = 0;
            var random = new Random();
            var address = IPAddress.Parse(server);
            try
            {
                using (var udp = new UdpClient(address.AddressFamily))
                {
                    udp.Client.ReceiveTimeout = timeout;
                    udp.Connect(address, port);
                    for (int i = 0; i < tries && lost < 2; i++)
                    {
                        ushort id = (ushort)random.Next(1, 65535);
                        byte[] q = Query(id);
                        var watch = Stopwatch.StartNew();
                        udp.Send(q, q.Length);
                        try
                        {
                            byte[] a;
                            var from = new IPEndPoint(address, port);
                            do { a = udp.Receive(ref from); }
                            while (a.Length < 12 || a[0] != q[0] || a[1] != q[1] || (a[2] & 0x80) == 0);
                            if (i > 0) times.Add(watch.Elapsed.TotalMilliseconds);   // the first request only warms things up
                        }
                        catch (SocketException) { lost++; }
                    }
                }
            }
            catch (SocketException) { return null; }
            return times.Count == 0 ? (double?)null : times.OrderBy(t => t).ElementAt(times.Count / 2);
        }
    }
}
