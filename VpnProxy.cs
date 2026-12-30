using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace TerraLume
{
    internal sealed class ProxyServer
    {
        public string Id = Guid.NewGuid().ToString("N");
        public string Name = "";
        public string Protocol = "socks5"; // "socks5" | "http"
        public string Host = "";
        public int Port = 0;
        public string Username = "";
        public string Password = "";
        public int PingMs = -1; // -1 = not checked, -2 = offline
        public bool Alive = false;
    }

    internal sealed class LocalProxyBridge
    {
        private sealed class DnsEntry
        {
            public IPAddress Addr;
            public DateTime Expires;
        }
        private static readonly object DnsLock = new object();
        private static readonly Dictionary<string, DnsEntry> DnsCache = new Dictionary<string, DnsEntry>(StringComparer.OrdinalIgnoreCase);
        private static readonly TimeSpan DnsTtl = TimeSpan.FromMinutes(5);

        private TcpListener _listener;
        private Thread _acceptThread;
        private volatile bool _running;
        private volatile bool _enabled;
        private volatile bool _splitOnly;
        private volatile string[] _splitDomains = new string[0];
        private volatile ProxyServer _active;
        private volatile ProxyServer[] _backups = new ProxyServer[0];
        private long _proxiedCount;
        private long _directCount;
        private long _failedCount;
        private long _failoverCount;

        public int Port { get; private set; }
        public bool Enabled { get { return _enabled; } }
        public bool SplitOnly { get { return _splitOnly; } }
        public ProxyServer ActiveServer { get { return _active; } }
        public long ProxiedCount { get { return Interlocked.Read(ref _proxiedCount); } }
        public long DirectCount { get { return Interlocked.Read(ref _directCount); } }
        public long FailedCount { get { return Interlocked.Read(ref _failedCount); } }
        public long FailoverCount { get { return Interlocked.Read(ref _failoverCount); } }

        public void ResetStats()
        {
            Interlocked.Exchange(ref _proxiedCount, 0);
            Interlocked.Exchange(ref _directCount, 0);
            Interlocked.Exchange(ref _failedCount, 0);
            Interlocked.Exchange(ref _failoverCount, 0);
        }

        public void SetBackups(List<ProxyServer> servers, ProxyServer primary)
        {
            if (servers == null || servers.Count <= 1)
            {
                _backups = new ProxyServer[0];
                return;
            }
            List<ProxyServer> list = new List<ProxyServer>();
            for (int i = 0; i < servers.Count; i++)
            {
                ProxyServer s = servers[i];
                if (s == null) continue;
                if (primary != null && string.Equals(s.Id, primary.Id, StringComparison.OrdinalIgnoreCase)) continue;
                if (s.Alive || s.PingMs >= 0) list.Add(s);
            }
            list.Sort(delegate (ProxyServer a, ProxyServer b)
            {
                int pa = a.PingMs >= 0 ? a.PingMs : int.MaxValue;
                int pb = b.PingMs >= 0 ? b.PingMs : int.MaxValue;
                return pa.CompareTo(pb);
            });
            _backups = list.ToArray();
        }

        public void Start()
        {
            if (_running) return;
            // Гарантируем, что фоновые задачи поиска и картинок никогда не ждут потоки ThreadPool
            try
            {
                int minW, minIo;
                ThreadPool.GetMinThreads(out minW, out minIo);
                int wantW = Math.Max(minW, 64);
                int wantIo = Math.Max(minIo, 64);
                if (wantW != minW || wantIo != minIo)
                    ThreadPool.SetMinThreads(wantW, wantIo);
            }
            catch { }
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start(512);
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _running = true;
            _acceptThread = new Thread(AcceptLoop);
            _acceptThread.IsBackground = true;
            _acceptThread.Name = "TerraLumeProxyBridge";
            _acceptThread.Start();
        }

        public void Stop()
        {
            _running = false;
            try { if (_listener != null) _listener.Stop(); } catch { }
        }

        public void SetRoute(bool enabled, ProxyServer server)
        {
            SetRoute(enabled, server, _splitOnly, _splitDomains);
        }

        public void SetRoute(bool enabled, ProxyServer server, bool splitOnly, string[] domains)
        {
            _active = server;
            _splitOnly = splitOnly;
            _splitDomains = domains ?? new string[0];
            _enabled = enabled && server != null && !string.IsNullOrEmpty(server.Host) && server.Port > 0 && server.Port <= 65535;
        }

        public static bool HostMatchesList(string host, string[] domains)
        {
            if (string.IsNullOrEmpty(host) || domains == null || domains.Length == 0)
                return false;
            string h = host.Trim().TrimEnd('.').ToLowerInvariant();
            for (int i = 0; i < domains.Length; i++)
            {
                string d = (domains[i] ?? "").Trim().TrimStart('*', '.').TrimEnd('.').ToLowerInvariant();
                if (d.Length == 0) continue;
                if (h == d || h.EndsWith("." + d, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private void AcceptLoop()
        {
            while (_running)
            {
                try
                {
                    TcpClient client = _listener.AcceptTcpClient();
                    client.NoDelay = true;
                    client.ReceiveBufferSize = 65536;
                    client.SendBufferSize = 65536;
                    // Быстрый пул (64 min threads) + асинхронный IOCP-релей — без создания 1 МБ OS-потока на каждое соединение!
                    ThreadPool.QueueUserWorkItem(HandleClient, client);
                }
                catch
                {
                    if (!_running) break;
                }
            }
        }

        private void HandleClient(object state)
        {
            TcpClient client = state as TcpClient;
            if (client == null) return;
            TcpClient upstream = null;
            bool handedOff = false;

            try
            {
                client.ReceiveTimeout = 15000;
                client.SendTimeout = 15000;
                NetworkStream cStream = client.GetStream();

                // Read HTTP request header block (up to 64 KB)
                byte[] headerBytes;
                int bodyStart;
                int bytesRead = ReadHeaders(cStream, out headerBytes, out bodyStart);
                if (bytesRead <= 0) return;

                string headerText = Encoding.ASCII.GetString(headerBytes, 0, bodyStart);
                string[] lines = headerText.Split(new string[] { "\r\n" }, StringSplitOptions.None);
                if (lines.Length == 0) return;
                string[] reqParts = lines[0].Split(' ');
                if (reqParts.Length < 3) return;

                string method = reqParts[0].ToUpperInvariant();
                string target = reqParts[1];
                string version = reqParts[2];
                bool isConnect = (method == "CONNECT");

                string destHost = "";
                int destPort = 80;
                if (isConnect)
                {
                    SplitHostPort(target, 443, out destHost, out destPort);
                }
                else
                {
                    Uri u;
                    if (Uri.TryCreate(target, UriKind.Absolute, out u))
                    {
                        destHost = u.Host;
                        destPort = u.Port > 0 ? u.Port : (u.Scheme == "https" ? 443 : 80);
                    }
                    else
                    {
                        for (int i = 1; i < lines.Length; i++)
                        {
                            if (lines[i].StartsWith("Host:", StringComparison.OrdinalIgnoreCase))
                            {
                                SplitHostPort(lines[i].Substring(5).Trim(), 80, out destHost, out destPort);
                                break;
                            }
                        }
                    }
                }
                if (string.IsNullOrEmpty(destHost)) return;

                bool useProxy = _enabled;
                ProxyServer ps = _active;
                if (useProxy && ps == null) useProxy = false;

                // Never route loopback back through upstream proxy
                if (useProxy && IsLoopbackHost(destHost))
                    useProxy = false;

                // Split tunneling: route only user-listed domains through proxy when SplitOnly is enabled
                if (useProxy && _splitOnly && !HostMatchesList(destHost, _splitDomains))
                    useProxy = false;

                Stream uStream;
                if (!useProxy)
                {
                    Interlocked.Increment(ref _directCount);
                    upstream = ConnectTcp(destHost, destPort, 4500);
                    uStream = upstream.GetStream();
                    if (isConnect)
                    {
                        if (cStream != null)
                        {
                            byte[] ok = Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection Established\r\n\r\n");
                            cStream.Write(ok, 0, ok.Length);
                        }
                    }
                    else
                    {
                        byte[] rewritten = RewriteHttpRequest(headerText, target, bytesRead, headerBytes, bodyStart);
                        uStream.Write(rewritten, 0, rewritten.Length);
                    }
                }
                else
                {
                    Interlocked.Increment(ref _proxiedCount);
                    ProxyServer usedPs = ps;
                    try
                    {
                        upstream = OpenUpstreamViaProxy(usedPs, destHost, destPort, isConnect, headerText, target, bytesRead, headerBytes, bodyStart, cStream, 6000, out uStream);
                    }
                    catch
                    {
                        ProxyServer[] bks = _backups;
                        if (bks != null && bks.Length > 0)
                        {
                            upstream = OpenUpstreamViaProxy(bks[0], destHost, destPort, isConnect, headerText, target, bytesRead, headerBytes, bodyStart, cStream, 4500, out uStream);
                            _active = bks[0];
                            Interlocked.Increment(ref _failoverCount);
                        }
                        else
                        {
                            throw;
                        }
                    }
                    if (upstream == null) return;
                }

                client.ReceiveTimeout = 60000;
                client.SendTimeout = 60000;
                upstream.ReceiveTimeout = 60000;
                upstream.SendTimeout = 60000;
                // Асинхронный IOCP-релей: 0 заблокированных потоков на время жизни keep-alive соединения!
                StartAsyncRelay(client, upstream, cStream, uStream);
                handedOff = true;
            }
            catch
            {
                Interlocked.Increment(ref _failedCount);
                try
                {
                    byte[] err = Encoding.ASCII.GetBytes("HTTP/1.1 502 Bad Gateway\r\n\r\n");
                    if (client.Connected) client.GetStream().Write(err, 0, err.Length);
                }
                catch { }
            }
            finally
            {
                if (!handedOff)
                {
                    try { if (upstream != null) upstream.Close(); } catch { }
                    try { client.Close(); } catch { }
                }
            }
        }

        private static IPAddress ResolveCachedIpv4(string host)
        {
            IPAddress literal;
            if (IPAddress.TryParse(host, out literal))
                return literal;
            DateTime now = DateTime.UtcNow;
            lock (DnsLock)
            {
                DnsEntry ce;
                if (DnsCache.TryGetValue(host, out ce) && ce.Expires > now)
                    return ce.Addr;
            }
            IPAddress chosen = null;
            try
            {
                IPAddress[] addrs = Dns.GetHostAddresses(host);
                for (int i = 0; i < addrs.Length; i++)
                {
                    if (addrs[i].AddressFamily == AddressFamily.InterNetwork)
                    {
                        chosen = addrs[i];
                        break;
                    }
                }
                if (chosen == null && addrs.Length > 0)
                    chosen = addrs[0];
            }
            catch { }
            if (chosen != null)
            {
                lock (DnsLock)
                {
                    if (DnsCache.Count > 512) DnsCache.Clear();
                    DnsCache[host] = new DnsEntry { Addr = chosen, Expires = now.Add(DnsTtl) };
                }
            }
            return chosen;
        }

        private static void EvictDns(string host)
        {
            lock (DnsLock) { DnsCache.Remove(host); }
        }

        private static TcpClient ConnectTcp(string host, int port, int timeoutMs)
        {
            IPAddress ip = ResolveCachedIpv4(host);
            TcpClient tcp = (ip != null) ? new TcpClient(ip.AddressFamily) : new TcpClient();
            tcp.NoDelay = true;
            tcp.ReceiveBufferSize = 65536;
            tcp.SendBufferSize = 65536;
            try
            {
                IAsyncResult ar = (ip != null)
                    ? tcp.BeginConnect(ip, port, null, null)
                    : tcp.BeginConnect(host, port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(timeoutMs))
                {
                    tcp.Close();
                    if (ip != null) EvictDns(host);
                    throw new TimeoutException("Connect timeout");
                }
                tcp.EndConnect(ar);
                return tcp;
            }
            catch
            {
                if (ip != null) EvictDns(host);
                try { tcp.Close(); } catch { }
                throw;
            }
        }

        private static TcpClient ConnectSocks5(ProxyServer ps, string destHost, int destPort, int timeoutMs)
        {
            TcpClient tcp = ConnectTcp(ps.Host, ps.Port, timeoutMs);
            try
            {
                tcp.ReceiveTimeout = timeoutMs;
                tcp.SendTimeout = timeoutMs;
                NetworkStream s = tcp.GetStream();
                bool hasAuth = !string.IsNullOrEmpty(ps.Username);
                if (hasAuth)
                    s.Write(new byte[] { 0x05, 0x02, 0x00, 0x02 }, 0, 4);
                else
                    s.Write(new byte[] { 0x05, 0x01, 0x00 }, 0, 3);

                byte[] methodResp = ReadExact(s, 2);
                if (methodResp[0] != 0x05) throw new IOException("Bad SOCKS5 version");
                if (methodResp[1] == 0x02)
                {
                    byte[] ub = Encoding.UTF8.GetBytes(ps.Username ?? "");
                    byte[] pb = Encoding.UTF8.GetBytes(ps.Password ?? "");
                    byte[] auth = new byte[3 + ub.Length + pb.Length];
                    auth[0] = 0x01;
                    auth[1] = (byte)ub.Length;
                    Buffer.BlockCopy(ub, 0, auth, 2, ub.Length);
                    auth[2 + ub.Length] = (byte)pb.Length;
                    Buffer.BlockCopy(pb, 0, auth, 3 + ub.Length, pb.Length);
                    s.Write(auth, 0, auth.Length);
                    byte[] ar = ReadExact(s, 2);
                    if (ar[1] != 0x00) throw new IOException("SOCKS5 auth failed");
                }
                else if (methodResp[1] != 0x00)
                {
                    throw new IOException("SOCKS5 auth method rejected");
                }

                IPAddress ip;
                byte[] req;
                if (IPAddress.TryParse(destHost, out ip) && ip.AddressFamily == AddressFamily.InterNetwork)
                {
                    byte[] ab = ip.GetAddressBytes();
                    req = new byte[10];
                    req[0] = 0x05; req[1] = 0x01; req[2] = 0x00; req[3] = 0x01;
                    Buffer.BlockCopy(ab, 0, req, 4, 4);
                    req[8] = (byte)(destPort >> 8);
                    req[9] = (byte)(destPort & 0xFF);
                }
                else
                {
                    byte[] hb = Encoding.ASCII.GetBytes(destHost);
                    req = new byte[7 + hb.Length];
                    req[0] = 0x05; req[1] = 0x01; req[2] = 0x00; req[3] = 0x03;
                    req[4] = (byte)hb.Length;
                    Buffer.BlockCopy(hb, 0, req, 5, hb.Length);
                    req[5 + hb.Length] = (byte)(destPort >> 8);
                    req[6 + hb.Length] = (byte)(destPort & 0xFF);
                }
                s.Write(req, 0, req.Length);

                byte[] rep = ReadExact(s, 4);
                if (rep[0] != 0x05 || rep[1] != 0x00)
                    throw new IOException("SOCKS5 connect rejected: " + rep[1]);

                int atyp = rep[3];
                if (atyp == 0x01) ReadExact(s, 6);
                else if (atyp == 0x03) { byte[] ln = ReadExact(s, 1); ReadExact(s, ln[0] + 2); }
                else if (atyp == 0x04) ReadExact(s, 18);
                return tcp;
            }
            catch
            {
                tcp.Close();
                throw;
            }
        }

        private static byte[] ReadExact(Stream s, int count)
        {
            byte[] buf = new byte[count];
            int off = 0;
            while (off < count)
            {
                int n = s.Read(buf, off, count - off);
                if (n <= 0) throw new EndOfStreamException();
                off += n;
            }
            return buf;
        }

        private static int ReadHeaders(Stream s, out byte[] buf, out int headerEnd)
        {
            buf = new byte[8192];
            int total = 0;
            headerEnd = -1;
            while (total < 65536)
            {
                if (total == buf.Length)
                {
                    byte[] grown = new byte[buf.Length * 2];
                    Buffer.BlockCopy(buf, 0, grown, 0, total);
                    buf = grown;
                }
                int n = s.Read(buf, total, buf.Length - total);
                if (n <= 0) return -1;
                total += n;
                for (int i = Math.Max(0, total - n - 3); i <= total - 4; i++)
                {
                    if (buf[i] == 13 && buf[i + 1] == 10 && buf[i + 2] == 13 && buf[i + 3] == 10)
                    {
                        headerEnd = i + 4;
                        return total;
                    }
                }
            }
            return -1;
        }

        private static byte[] RewriteHttpRequest(string headerText, string target, int totalRead, byte[] rawBuf, int bodyStart)
        {
            string[] lines = headerText.Split(new string[] { "\r\n" }, StringSplitOptions.None);
            string[] req = lines[0].Split(' ');
            Uri u;
            string path = target;
            if (Uri.TryCreate(target, UriKind.Absolute, out u))
                path = string.IsNullOrEmpty(u.PathAndQuery) ? "/" : u.PathAndQuery;

            StringBuilder sb = new StringBuilder();
            sb.Append(req[0]).Append(' ').Append(path).Append(' ').Append(req[2]).Append("\r\n");
            for (int i = 1; i < lines.Length; i++)
            {
                if (lines[i].Length == 0) continue;
                if (lines[i].StartsWith("Proxy-Connection:", StringComparison.OrdinalIgnoreCase)) continue;
                sb.Append(lines[i]).Append("\r\n");
            }
            sb.Append("\r\n");
            byte[] hb = Encoding.ASCII.GetBytes(sb.ToString());
            int extra = totalRead - bodyStart;
            if (extra <= 0) return hb;
            byte[] all = new byte[hb.Length + extra];
            Buffer.BlockCopy(hb, 0, all, 0, hb.Length);
            Buffer.BlockCopy(rawBuf, bodyStart, all, hb.Length, extra);
            return all;
        }

        private sealed class RelaySession
        {
            public readonly TcpClient Client;
            public readonly TcpClient Upstream;
            private int _remaining = 2;

            public RelaySession(TcpClient client, TcpClient upstream)
            {
                Client = client;
                Upstream = upstream;
            }

            public void Pump(Stream src, Stream dst, TcpClient dstCli)
            {
                byte[] buf = new byte[131072];
                ReadNext(src, dst, dstCli, buf);
            }

            private void ReadNext(Stream src, Stream dst, TcpClient dstCli, byte[] buf)
            {
                try
                {
                    src.BeginRead(buf, 0, buf.Length, delegate (IAsyncResult ar)
                    {
                        int n = 0;
                        try
                        {
                            n = src.EndRead(ar);
                        }
                        catch
                        {
                            FinishHalf(dstCli);
                            return;
                        }
                        if (n <= 0)
                        {
                            FinishHalf(dstCli);
                            return;
                        }
                        try
                        {
                            dst.BeginWrite(buf, 0, n, delegate (IAsyncResult war)
                            {
                                try
                                {
                                    dst.EndWrite(war);
                                }
                                catch
                                {
                                    FinishHalf(dstCli);
                                    return;
                                }
                                ReadNext(src, dst, dstCli, buf);
                            }, null);
                        }
                        catch
                        {
                            FinishHalf(dstCli);
                        }
                    }, null);
                }
                catch
                {
                    FinishHalf(dstCli);
                }
            }

            private void FinishHalf(TcpClient dstCli)
            {
                try { dstCli.Client.Shutdown(SocketShutdown.Send); } catch { }
                if (Interlocked.Decrement(ref _remaining) == 0)
                {
                    try { Upstream.Close(); } catch { }
                    try { Client.Close(); } catch { }
                }
            }
        }

        private static void StartAsyncRelay(TcpClient client, TcpClient upstream, Stream a, Stream b)
        {
            try
            {
                client.NoDelay = true;
                upstream.NoDelay = true;
                client.ReceiveBufferSize = 262144;
                client.SendBufferSize = 262144;
                upstream.ReceiveBufferSize = 262144;
                upstream.SendBufferSize = 262144;
            }
            catch { }
            RelaySession session = new RelaySession(client, upstream);
            session.Pump(a, b, upstream);
            session.Pump(b, a, client);
        }

        private static void SplitHostPort(string input, int defaultPort, out string host, out int port)
        {
            host = "";
            port = defaultPort;
            if (string.IsNullOrEmpty(input)) return;
            input = input.Trim();
            if (input.StartsWith("["))
            {
                int rb = input.IndexOf(']');
                if (rb > 0)
                {
                    host = input.Substring(1, rb - 1);
                    if (rb + 2 < input.Length && input[rb + 1] == ':')
                        int.TryParse(input.Substring(rb + 2), out port);
                    return;
                }
            }
            int idx = input.LastIndexOf(':');
            if (idx > 0 && int.TryParse(input.Substring(idx + 1), out port))
                host = input.Substring(0, idx);
            else
                host = input;
        }

        private static bool AcceptProxyHopCert(object sender, X509Certificate cert, X509Chain chain, SslPolicyErrors errors)
        {
            // Ослабляем проверку ТОЛЬКО для хопа до самого HTTPS-прокси (как curl --proxy-insecure).
            // Конечный TLS-сертификат каждого сайта WebView2 проверяет строго сам внутри туннеля.
            return true;
        }

        internal static TcpClient OpenUpstreamViaProxy(ProxyServer ps, string destHost, int destPort, bool isConnect, string headerText, string target, int bytesRead, byte[] headerBytes, int bodyStart, Stream cStream, int timeoutMs, out Stream uStream)
        {
            TcpClient upstream = null;
            uStream = null;
            bool isHttpsProxy = string.Equals(ps.Protocol, "https", StringComparison.OrdinalIgnoreCase);
            bool isHttpProxy = string.Equals(ps.Protocol, "http", StringComparison.OrdinalIgnoreCase);
            if (isHttpProxy || isHttpsProxy)
            {
                upstream = ConnectTcp(ps.Host, ps.Port, timeoutMs);
                try
                {
                    upstream.ReceiveTimeout = timeoutMs;
                    upstream.SendTimeout = timeoutMs;
                    Stream hop = upstream.GetStream();
                    if (isHttpsProxy)
                    {
                        SslStream ssl = new SslStream(hop, false, AcceptProxyHopCert);
                        ssl.ReadTimeout = timeoutMs;
                        ssl.WriteTimeout = timeoutMs;
                        ssl.AuthenticateAsClient(ps.Host, null, SslProtocols.Tls12, false);
                        hop = ssl;
                    }
                    uStream = hop;
                    string authHdr = "";
                    if (!string.IsNullOrEmpty(ps.Username))
                    {
                        string tok = Convert.ToBase64String(Encoding.UTF8.GetBytes(ps.Username + ":" + (ps.Password ?? "")));
                        authHdr = "Proxy-Authorization: Basic " + tok + "\r\n";
                    }

                    if (isConnect)
                    {
                        string req = "CONNECT " + destHost + ":" + destPort + " HTTP/1.1\r\n"
                            + "Host: " + destHost + ":" + destPort + "\r\n"
                            + authHdr
                            + "Proxy-Connection: keep-alive\r\n\r\n";
                        byte[] rb = Encoding.ASCII.GetBytes(req);
                        uStream.Write(rb, 0, rb.Length);
                        uStream.Flush();
                        byte[] respBuf;
                        int respEnd;
                        int respRead = ReadHeaders(uStream, out respBuf, out respEnd);
                        if (respRead <= 0) throw new IOException("Empty proxy response");
                        string respLine = Encoding.ASCII.GetString(respBuf, 0, Math.Min(respEnd, 64));
                        if (respLine.IndexOf(" 200", StringComparison.Ordinal) < 0)
                            throw new IOException("HTTP proxy rejected CONNECT");
                        if (cStream != null)
                        {
                            byte[] ok = Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection Established\r\n\r\n");
                            cStream.Write(ok, 0, ok.Length);
                        }
                    }
                    else
                    {
                        string req = headerText;
                        if (!string.IsNullOrEmpty(authHdr))
                            req = req.Substring(0, req.Length - 2) + authHdr + "\r\n";
                        byte[] rb = Encoding.ASCII.GetBytes(req);
                        uStream.Write(rb, 0, rb.Length);
                        if (bytesRead > bodyStart)
                            uStream.Write(headerBytes, bodyStart, bytesRead - bodyStart);
                        uStream.Flush();
                    }
                    return upstream;
                }
                catch
                {
                    try { if (upstream != null) upstream.Close(); } catch { }
                    throw;
                }
            }

            upstream = ConnectSocks5(ps, destHost, destPort, timeoutMs);
            try
            {
                uStream = upstream.GetStream();
                if (isConnect)
                {
                    if (cStream != null)
                    {
                        byte[] ok = Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection Established\r\n\r\n");
                        cStream.Write(ok, 0, ok.Length);
                    }
                }
                else
                {
                    byte[] rewritten = RewriteHttpRequest(headerText, target, bytesRead, headerBytes, bodyStart);
                    uStream.Write(rewritten, 0, rewritten.Length);
                }
                return upstream;
            }
            catch
            {
                try { if (upstream != null) upstream.Close(); } catch { }
                throw;
            }
        }

        private static bool IsLoopbackHost(string host)
        {
            if (string.IsNullOrEmpty(host)) return false;
            string h = host.Trim().TrimEnd('.').ToLowerInvariant();
            if (h == "localhost" || h == "127.0.0.1" || h == "::1" || h == "[::1]") return true;
            if (h.StartsWith("127.")) return true;
            if (h.EndsWith(".local") || h.EndsWith(".lan") || h.EndsWith(".internal") || h.EndsWith(".localhost")) return true;
            return false;
        }
    }

    internal static class ProxyStore
    {
        private static readonly string DataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TerraLume");
        private static readonly string FilePath = Path.Combine(DataDir, "proxies.json");
        private static readonly object LockObj = new object();

        public static string SelectedId = "";
        public static bool Enabled = false;
        public static bool SplitOnly = false;
        public static string SplitDomainsText = "";
        public static string SubUrl = "";

        public static readonly string[] PresetYouTube = new string[]
        {
            "youtube.com", "youtu.be", "googlevideo.com", "ytimg.com",
            "ggpht.com", "youtubei.googleapis.com", "googleusercontent.com"
        };
        public static readonly string[] PresetDiscord = new string[]
        {
            "discord.com", "discordapp.com", "discordapp.net", "discord.gg",
            "discord.media", "discordcdn.com", "discordstatus.com"
        };
        public static readonly string[] PresetAi = new string[]
        {
            "chatgpt.com", "openai.com", "oaistatic.com", "oaiusercontent.com",
            "gemini.google.com", "aistudio.google.com", "claude.ai", "anthropic.com", "perplexity.ai"
        };
        public static readonly string[] PresetSocial = new string[]
        {
            "x.com", "twitter.com", "twimg.com", "instagram.com",
            "cdninstagram.com", "facebook.com", "fbcdn.net", "threads.net"
        };

        public static string[] GetPresetDomains(string key)
        {
            if (key == "youtube") return PresetYouTube;
            if (key == "discord") return PresetDiscord;
            if (key == "ai") return PresetAi;
            if (key == "social") return PresetSocial;
            return new string[0];
        }

        public static bool IsPresetActive(string text, string key)
        {
            string[] target = GetPresetDomains(key);
            if (target.Length == 0) return false;
            string[] current = ParseDomainList(text);
            if (current.Length == 0) return false;
            HashSet<string> set = new HashSet<string>(current, StringComparer.OrdinalIgnoreCase);
            return set.Contains(target[0]);
        }

        public static string TogglePresetInText(string text, string key)
        {
            string[] target = GetPresetDomains(key);
            if (target.Length == 0) return text ?? "";
            List<string> list = new List<string>(ParseDomainList(text));
            HashSet<string> set = new HashSet<string>(list, StringComparer.OrdinalIgnoreCase);
            bool active = set.Contains(target[0]);
            if (active)
            {
                HashSet<string> rem = new HashSet<string>(target, StringComparer.OrdinalIgnoreCase);
                list.RemoveAll(delegate (string d) { return rem.Contains(d); });
            }
            else
            {
                for (int i = 0; i < target.Length; i++)
                {
                    if (!set.Contains(target[i]))
                    {
                        list.Add(target[i]);
                        set.Add(target[i]);
                    }
                }
            }
            return string.Join("\n", list.ToArray());
        }

        public static string[] ParseDomainList(string text)
        {
            List<string> list = new List<string>();
            if (string.IsNullOrEmpty(text)) return list.ToArray();
            string[] parts = text.Split(new char[] { '\r', '\n', ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string s = parts[i].Trim().ToLowerInvariant();
                if (s.StartsWith("https://")) s = s.Substring(8);
                else if (s.StartsWith("http://")) s = s.Substring(7);
                int sl = s.IndexOf('/');
                if (sl > 0) s = s.Substring(0, sl);
                s = s.TrimStart('*', '.').TrimEnd('.');
                if (s.Length >= 3 && s.Contains(".") && !list.Contains(s))
                    list.Add(s);
            }
            return list.ToArray();
        }

        static ProxyStore()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        }

        public static List<ProxyServer> Load()
        {
            List<ProxyServer> list = new List<ProxyServer>();
            lock (LockObj)
            {
                try
                {
                    if (!File.Exists(FilePath)) return list;
                    string json = File.ReadAllText(FilePath, Encoding.UTF8).TrimStart('\uFEFF');
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    Dictionary<string, object> root = js.DeserializeObject(json) as Dictionary<string, object>;
                    if (root == null) return list;
                    object oEn, oSel, oSub, oArr, oSp, oDm;
                    if (root.TryGetValue("enabled", out oEn)) Enabled = Convert.ToBoolean(oEn);
                    if (root.TryGetValue("selected", out oSel)) SelectedId = Convert.ToString(oSel) ?? "";
                    if (root.TryGetValue("sub_url", out oSub)) SubUrl = Convert.ToString(oSub) ?? "";
                    if (root.TryGetValue("split_only", out oSp)) SplitOnly = Convert.ToBoolean(oSp);
                    if (root.TryGetValue("split_domains", out oDm)) SplitDomainsText = Convert.ToString(oDm) ?? "";
                    if (root.TryGetValue("servers", out oArr))
                    {
                        object[] arr = oArr as object[];
                        if (arr != null)
                        {
                            for (int i = 0; i < arr.Length; i++)
                            {
                                Dictionary<string, object> d = arr[i] as Dictionary<string, object>;
                                if (d == null) continue;
                                object id, nm, pr, ho, po, us, pw;
                                string host = d.TryGetValue("host", out ho) ? Convert.ToString(ho) : "";
                                int port = d.TryGetValue("port", out po) ? Convert.ToInt32(po) : 0;
                                if (string.IsNullOrEmpty(host) || port <= 0) continue;
                                list.Add(new ProxyServer
                                {
                                    Id = d.TryGetValue("id", out id) && !string.IsNullOrEmpty(Convert.ToString(id)) ? Convert.ToString(id) : Guid.NewGuid().ToString("N"),
                                    Name = d.TryGetValue("name", out nm) ? Convert.ToString(nm) : (host + ":" + port),
                                    Protocol = d.TryGetValue("protocol", out pr) ? Convert.ToString(pr) : "socks5",
                                    Host = host,
                                    Port = port,
                                    Username = d.TryGetValue("user", out us) ? Convert.ToString(us) : "",
                                    Password = d.TryGetValue("pass", out pw) ? Convert.ToString(pw) : ""
                                });
                            }
                        }
                    }
                }
                catch { }
            }
            return list;
        }

        public static void Save(List<ProxyServer> servers)
        {
            lock (LockObj)
            {
                try
                {
                    Directory.CreateDirectory(DataDir);
                    List<Dictionary<string, object>> arr = new List<Dictionary<string, object>>();
                    if (servers != null)
                    {
                        for (int i = 0; i < servers.Count; i++)
                        {
                            Dictionary<string, object> d = new Dictionary<string, object>();
                            d["id"] = servers[i].Id;
                            d["name"] = servers[i].Name;
                            d["protocol"] = servers[i].Protocol;
                            d["host"] = servers[i].Host;
                            d["port"] = servers[i].Port;
                            d["user"] = servers[i].Username ?? "";
                            d["pass"] = servers[i].Password ?? "";
                            arr.Add(d);
                        }
                    }
                    Dictionary<string, object> root = new Dictionary<string, object>();
                    root["enabled"] = Enabled;
                    root["selected"] = SelectedId ?? "";
                    root["sub_url"] = SubUrl ?? "";
                    root["split_only"] = SplitOnly;
                    root["split_domains"] = SplitDomainsText ?? "";
                    root["servers"] = arr;
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    string tmp = FilePath + ".tmp";
                    File.WriteAllText(tmp, js.Serialize(root), new UTF8Encoding(false));
                    if (File.Exists(FilePath)) File.Delete(FilePath);
                    File.Move(tmp, FilePath);
                }
                catch { }
            }
        }

        public static ProxyServer ParseLine(string line, string defaultProto)
        {
            if (string.IsNullOrEmpty(line)) return null;
            string s = line.Trim();
            if (s.Length == 0 || s.StartsWith("#")) return null;

            string proto = string.IsNullOrEmpty(defaultProto) ? "socks5" : defaultProto.ToLowerInvariant();
            string user = "";
            string pass = "";
            string name = "";

            int hashIdx = s.IndexOf('#');
            if (hashIdx > 0)
            {
                name = Uri.UnescapeDataString(s.Substring(hashIdx + 1).Trim());
                s = s.Substring(0, hashIdx).Trim();
            }

            if (s.StartsWith("socks5://", StringComparison.OrdinalIgnoreCase)) { proto = "socks5"; s = s.Substring(9); }
            else if (s.StartsWith("socks://", StringComparison.OrdinalIgnoreCase)) { proto = "socks5"; s = s.Substring(8); }
            else if (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) { proto = "http"; s = s.Substring(7); }
            else if (s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) { proto = "https"; s = s.Substring(8); }

            int slashIdx = s.IndexOf('/');
            if (slashIdx > 0) s = s.Substring(0, slashIdx);

            int atIdx = s.LastIndexOf('@');
            if (atIdx > 0)
            {
                string auth = s.Substring(0, atIdx);
                s = s.Substring(atIdx + 1);
                int col = auth.IndexOf(':');
                if (col >= 0) { user = Uri.UnescapeDataString(auth.Substring(0, col)); pass = Uri.UnescapeDataString(auth.Substring(col + 1)); }
                else { user = Uri.UnescapeDataString(auth); }
            }

            int pIdx = s.LastIndexOf(':');
            if (pIdx <= 0) return null;
            string host = s.Substring(0, pIdx).Trim();
            if (host.IndexOf(':') >= 0 && !(host.StartsWith("[") && host.EndsWith("]"))) return null;
            int port;
            if (!int.TryParse(s.Substring(pIdx + 1).Trim(), out port) || port <= 0 || port > 65535)
                return null;
            if (string.IsNullOrEmpty(host) || host.IndexOf(' ') >= 0)
                return null;

            return new ProxyServer
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = string.IsNullOrEmpty(name) ? (host + ":" + port) : name,
                Protocol = proto,
                Host = host,
                Port = port,
                Username = user,
                Password = pass
            };
        }

        public static List<ProxyServer> ParseBatch(string text, string defaultProto)
        {
            List<ProxyServer> list = new List<ProxyServer>();
            if (string.IsNullOrEmpty(text)) return list;
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] lines = text.Split(new char[] { '\r', '\n', ';', ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string ln = lines[i].Trim();
                if (ln.Length == 0 || ln.StartsWith("#")) continue;
                ProxyServer ps = ParseLine(ln, defaultProto);
                if (ps == null) continue;
                string key = ps.Protocol.ToLowerInvariant() + "://" + ps.Host.ToLowerInvariant() + ":" + ps.Port;
                if (seen.Add(key)) list.Add(ps);
            }
            return list;
        }

        public static List<ProxyServer> ImportFromUrl(string url, out string error)
        {
            error = "";
            List<ProxyServer> found = new List<ProxyServer>();
            Uri u;
            if (!Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out u) || (u.Scheme != "http" && u.Scheme != "https"))
            {
                error = "Укажите корректную http/https ссылку на список серверов.";
                return found;
            }
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(u);
                req.Proxy = null;
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                req.Timeout = 7000;
                req.ReadWriteTimeout = 7000;
                req.UserAgent = "TerraLumeBrowser/1.0";
                string body;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    body = sr.ReadToEnd();

                string[] lines = body.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < lines.Length && found.Count < 80; i++)
                {
                    ProxyServer ps = ParseLine(lines[i], "http");
                    if (ps != null) found.Add(ps);
                }
                if (found.Count == 0)
                    error = "Не удалось найти серверы формата host:port или socks5://… по этой ссылке.";
            }
            catch (Exception ex)
            {
                error = "Ошибка загрузки списка: " + ex.Message;
            }
            return found;
        }

        public static void PingServer(ProxyServer ps)
        {
            if (ps == null || string.IsNullOrEmpty(ps.Host) || ps.Port <= 0) return;
            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                using (TcpClient tcp = new TcpClient())
                {
                    IAsyncResult ar = tcp.BeginConnect(ps.Host, ps.Port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(2200))
                    {
                        ps.Alive = false;
                        ps.PingMs = -2;
                        return;
                    }
                    tcp.EndConnect(ar);
                    sw.Stop();
                    ps.Alive = true;
                    ps.PingMs = (int)sw.ElapsedMilliseconds;
                }
            }
            catch
            {
                ps.Alive = false;
                ps.PingMs = -2;
            }
        }

        public static void PingAll(List<ProxyServer> servers)
        {
            if (servers == null || servers.Count == 0) return;
            List<Task> tasks = new List<Task>(servers.Count);
            for (int i = 0; i < servers.Count; i++)
            {
                ProxyServer s = servers[i];
                tasks.Add(Task.Factory.StartNew(delegate { PingServer(s); }));
            }
            Task.WaitAll(tasks.ToArray(), 5000);
        }

        public static string FindWarpCli()
        {
            string[] candidates = new string[]
            {
                @"C:\Program Files\Cloudflare\Cloudflare WARP\warp-cli.exe",
                @"C:\Program Files (x86)\Cloudflare\Cloudflare WARP\warp-cli.exe"
            };
            for (int i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(candidates[i]))
                    return candidates[i];
            }
            return "";
        }

        public static bool RunWarpCli(string exe, string args)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = args,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return false;
                    return p.WaitForExit(6000) && p.ExitCode == 0;
                }
            }
            catch { return false; }
        }

        public static Dictionary<string, bool> CheckSiteAccess(int localBridgePort)
        {
            Dictionary<string, bool> res = new Dictionary<string, bool>();
            string[][] targets = new string[][]
            {
                new string[] { "YouTube", "https://www.youtube.com/favicon.ico" },
                new string[] { "Gemini", "https://gemini.google.com/" },
                new string[] { "ChatGPT", "https://chatgpt.com/" }
            };
            List<Task> tasks = new List<Task>();
            object lk = new object();
            for (int i = 0; i < targets.Length; i++)
            {
                string label = targets[i][0];
                string url = targets[i][1];
                tasks.Add(Task.Factory.StartNew(delegate
                {
                    bool ok = false;
                    try
                    {
                        HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                        req.Method = "HEAD";
                        req.Proxy = new WebProxy("127.0.0.1", localBridgePort);
                        req.Timeout = 4500;
                        req.ReadWriteTimeout = 4500;
                        req.AllowAutoRedirect = true;
                        req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36";
                        using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                            ok = ((int)resp.StatusCode >= 200 && (int)resp.StatusCode < 400);
                    }
                    catch (WebException wex)
                    {
                        HttpWebResponse hr = wex.Response as HttpWebResponse;
                        if (hr != null && (int)hr.StatusCode < 500 && (int)hr.StatusCode != 451)
                            ok = true;
                    }
                    catch { }
                    lock (lk) { res[label] = ok; }
                }));
            }
            Task.WaitAll(tasks.ToArray(), 5500);
            return res;
        }

        public static ProxyServer VerifyAndPickBest(List<ProxyServer> servers, out string status)
        {
            status = "";
            if (servers == null || servers.Count == 0)
            {
                status = "Добавьте сервер в Настройки → VPN";
                return null;
            }

            PingAll(servers);
            List<ProxyServer> alive = new List<ProxyServer>();
            for (int i = 0; i < servers.Count; i++)
            {
                if (servers[i].Alive && servers[i].PingMs >= 0)
                    alive.Add(servers[i]);
            }
            if (alive.Count == 0)
            {
                status = "Серверы недоступны";
                return null;
            }
            alive.Sort(delegate (ProxyServer a, ProxyServer b) { return a.PingMs.CompareTo(b.PingMs); });

            // Проверяем до 5 самых быстрых через изолированный временный мост (не затрагивая текущий трафик браузера)
            ProxyServer bestForeign = null;
            string bestForeignStatus = "";
            ProxyServer bestAny = alive[0];
            string bestAnyStatus = alive[0].Name + " · " + alive[0].PingMs + " мс";

            LocalProxyBridge probe = new LocalProxyBridge();
            probe.Start();
            try
            {
                int limit = Math.Min(5, alive.Count);
                for (int i = 0; i < limit; i++)
                {
                    ProxyServer cand = alive[i];
                    probe.SetRoute(true, cand, false, null);
                    string cc = FetchCountryCode(probe.Port);
                    Dictionary<string, bool> sites = CheckSiteAccess(probe.Port);
                    bool ytOk = sites.ContainsKey("YouTube") && sites["YouTube"];
                    bool gemOk = sites.ContainsKey("Gemini") && sites["Gemini"];
                    string label = (string.IsNullOrEmpty(cc) ? cand.Name : cc) + " · " + cand.PingMs + " мс";
                    if (ytOk && gemOk && !string.Equals(cc, "RU", StringComparison.OrdinalIgnoreCase))
                    {
                        status = label + " (OK)";
                        return cand;
                    }
                    if (!string.Equals(cc, "RU", StringComparison.OrdinalIgnoreCase) && bestForeign == null)
                    {
                        bestForeign = cand;
                        bestForeignStatus = label;
                    }
                    if (i == 0)
                    {
                        if (string.Equals(cc, "RU", StringComparison.OrdinalIgnoreCase))
                            bestAnyStatus = "RU · " + cand.PingMs + " мс (YouTube/Gemini ограничены)";
                        else
                            bestAnyStatus = label;
                    }
                }
            }
            finally
            {
                probe.Stop();
            }

            if (bestForeign != null)
            {
                status = bestForeignStatus;
                return bestForeign;
            }
            status = bestAnyStatus;
            return bestAny;
        }

        private static string FetchCountryCode(int localBridgePort)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://ipwho.is/");
                req.Proxy = new WebProxy("127.0.0.1", localBridgePort);
                req.Timeout = 4000;
                req.ReadWriteTimeout = 4000;
                req.UserAgent = "TerraLumeBrowser/1.0";
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    string json = sr.ReadToEnd();
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    Dictionary<string, object> d = js.DeserializeObject(json) as Dictionary<string, object>;
                    object oCc;
                    if (d != null && d.TryGetValue("country_code", out oCc) && oCc != null)
                        return Convert.ToString(oCc).ToUpperInvariant();
                }
            }
            catch { }
            return "";
        }

        public static bool IsWarpListening()
        {
            try
            {
                using (TcpClient tcp = new TcpClient())
                {
                    IAsyncResult ar = tcp.BeginConnect("127.0.0.1", 40000, null, null);
                    bool ok = ar.AsyncWaitHandle.WaitOne(180);
                    if (ok) tcp.EndConnect(ar);
                    return ok;
                }
            }
            catch { return false; }
        }

        public static string FetchCurrentIpInfo(int localBridgePort)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://ipwho.is/");
                req.Proxy = new WebProxy("127.0.0.1", localBridgePort);
                req.Timeout = 6000;
                req.ReadWriteTimeout = 6000;
                req.UserAgent = "TerraLumeBrowser/1.0";
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    string json = sr.ReadToEnd();
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    Dictionary<string, object> d = js.DeserializeObject(json) as Dictionary<string, object>;
                    if (d == null) return "Не удалось определить";
                    object oIp, oCountry, oCity;
                    string ip = d.TryGetValue("ip", out oIp) ? Convert.ToString(oIp) : "";
                    string country = d.TryGetValue("country", out oCountry) ? Convert.ToString(oCountry) : "";
                    string city = d.TryGetValue("city", out oCity) ? Convert.ToString(oCity) : "";
                    if (string.IsNullOrEmpty(ip)) return "Не удалось определить";
                    return ip + (string.IsNullOrEmpty(country) ? "" : (" · " + country + (string.IsNullOrEmpty(city) ? "" : ", " + city)));
                }
            }
            catch (Exception ex)
            {
                return "Ошибка проверки: " + ex.Message;
            }
        }

        public static string RenderVpnPanelHtml(AppSettings cfg, bool enabled, string selectedId, List<ProxyServer> servers, string subUrl, string ipInfo, string statusMsg, bool warpListening)
        {
            return RenderVpnPanelHtml(cfg, enabled, selectedId, servers, subUrl, ipInfo, statusMsg, warpListening, !string.IsNullOrEmpty(FindWarpCli()), null);
        }

        public static string RenderVpnPanelHtml(AppSettings cfg, bool enabled, string selectedId, List<ProxyServer> servers, string subUrl, string ipInfo, string statusMsg, bool warpListening, bool warpInstalled, Dictionary<string, bool> siteChecks)
        {
            bool dark = cfg != null && cfg.IsDark;
            string accent = (cfg != null ? cfg.Accent : "#0F766E");
            string bg = dark ? "#202124" : "#FFFFFF";
            string cardBg = dark ? "#292A2D" : "#F8F9FA";
            string border = dark ? "#3C4043" : "#E5E7EB";
            string fg = dark ? "#E8EAED" : "#202124";
            string muted = dark ? "#9AA0A6" : "#64748B";
            string okCol = "#10B981";
            string errCol = "#EF4444";

            StringBuilder listSb = new StringBuilder();
            if (servers != null && servers.Count > 0)
            {
                for (int i = 0; i < servers.Count; i++)
                {
                    ProxyServer s = servers[i];
                    bool sel = string.Equals(s.Id, selectedId, StringComparison.OrdinalIgnoreCase);
                    string dotCls = s.PingMs >= 0 ? "dot ok" : (s.PingMs == -2 ? "dot bad" : "dot");
                    string pingTxt = s.PingMs >= 0 ? (s.PingMs + " мс") : (s.PingMs == -2 ? "офлайн" : "—");
                    listSb.Append("<div class=\"srv").Append(sel ? " sel" : "").Append("\" onclick=\"post({action:'select',id:'").Append(WebUtility.HtmlEncode(s.Id)).Append("'})\">")
                          .Append("<span class=\"").Append(dotCls).Append("\"></span>")
                          .Append("<div class=\"srv-m\"><div class=\"srv-n\">").Append(WebUtility.HtmlEncode(s.Name)).Append("</div>")
                          .Append("<div class=\"srv-s\">").Append(WebUtility.HtmlEncode(s.Protocol.ToUpperInvariant())).Append(" · ").Append(WebUtility.HtmlEncode(s.Host + ":" + s.Port)).Append("</div></div>")
                          .Append("<span class=\"srv-p\">").Append(pingTxt).Append("</span>")
                          .Append("<button type=\"button\" class=\"del\" onclick=\"event.stopPropagation();post({action:'delete',id:'").Append(WebUtility.HtmlEncode(s.Id)).Append("'})\">×</button>")
                          .Append("</div>");
                }
            }
            else
            {
                listSb.Append("<div class=\"hint\">Добавьте свой зарубежный SOCKS5/HTTP прокси (или ссылку от вашего провайдера).</div>");
            }

            string msgHtml = string.IsNullOrEmpty(statusMsg)
                ? ""
                : "<div class=\"msg\">" + WebUtility.HtmlEncode(statusMsg) + "</div>";

            return "<!DOCTYPE html><html lang=\"ru\"><head><meta charset=\"utf-8\"><style>"
                + "*{box-sizing:border-box;margin:0;padding:0}"
                + "html,body{background:" + bg + ";color:" + fg + ";font-family:\"Segoe UI\",system-ui,sans-serif;font-size:13px}"
                + "body{padding:12px;display:flex;flex-direction:column;gap:10px}"
                + ".hero{background:" + cardBg + ";border:1px solid " + (enabled ? okCol : border) + ";border-radius:14px;padding:12px;display:flex;align-items:center;justify-content:space-between;gap:8px}"
                + ".hero-t{font-size:14.5px;font-weight:700}"
                + ".hero-s{font-size:11px;color:" + muted + ";margin-top:2px}"
                + ".tgl{height:34px;padding:0 16px;border:none;border-radius:17px;font-size:12.5px;font-weight:600;cursor:pointer;color:#FFFFFF;background:" + (enabled ? okCol : accent) + "}"
                + ".sec{background:" + cardBg + ";border:1px solid " + border + ";border-radius:14px;padding:11px}"
                + ".sec-h{display:flex;align-items:center;justify-content:space-between;margin-bottom:8px;font-size:11.5px;font-weight:600;color:" + muted + ";text-transform:uppercase;letter-spacing:0.4px}"
                + ".seg{display:grid;grid-template-columns:1fr 1fr;gap:4px;background:" + bg + ";border:1px solid " + border + ";border-radius:10px;padding:3px;margin-bottom:8px}"
                + ".seg button{border:none;background:transparent;color:" + muted + ";height:28px;border-radius:7px;font-size:12px;font-weight:500;cursor:pointer}"
                + ".seg button.act{background:" + accent + ";color:#FFFFFF}"
                + "textarea{width:100%;height:76px;resize:vertical;border-radius:10px;border:1px solid " + border + ";background:" + bg + ";color:" + fg + ";padding:7px 9px;font-size:12px;font-family:Consolas,monospace;outline:none;margin-bottom:6px}"
                + "textarea:focus,input:focus,select:focus{border-color:" + accent + "}"
                + ".row{display:flex;gap:6px;margin-bottom:6px}"
                + "input,select{height:32px;border-radius:9px;border:1px solid " + border + ";background:" + bg + ";color:" + fg + ";padding:0 9px;font-size:12px;outline:none;width:100%}"
                + ".btn{width:100%;height:32px;border:none;border-radius:9px;background:" + accent + ";color:#FFFFFF;font-size:12px;font-weight:600;cursor:pointer}"
                + ".mini{border:1px solid " + border + ";background:transparent;color:" + fg + ";border-radius:8px;padding:3px 8px;font-size:11px;cursor:pointer;white-space:nowrap}"
                + ".mini:hover{border-color:" + accent + ";color:" + accent + "}"
                + ".srv{display:flex;align-items:center;gap:8px;padding:7px 9px;border-radius:9px;border:1px solid " + border + ";background:" + bg + ";margin-bottom:5px;cursor:pointer}"
                + ".srv.sel{border-color:" + accent + ";background:color-mix(in srgb," + accent + " 12%,transparent)}"
                + ".dot{width:7px;height:7px;border-radius:50%;background:" + muted + ";flex-shrink:0}"
                + ".dot.ok{background:" + okCol + "}.dot.bad{background:" + errCol + "}"
                + ".srv-m{flex:1;min-width:0}.srv-n{font-size:12px;font-weight:600;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}"
                + ".srv-s{font-size:10.5px;color:" + muted + ";white-space:nowrap;overflow:hidden;text-overflow:ellipsis}"
                + ".srv-p{font-size:10.5px;color:" + muted + ";white-space:nowrap}"
                + ".del{border:none;background:transparent;color:" + muted + ";font-size:14px;cursor:pointer;padding:0 3px}"
                + ".del:hover{color:" + errCol + "}"
                + ".hint{font-size:11.5px;color:" + muted + ";line-height:1.45}"
                + ".msg{padding:8px 10px;border-radius:10px;border:1px solid " + border + ";background:" + cardBg + ";font-size:11.5px;line-height:1.4}"
                + ".ip-row{display:flex;align-items:center;justify-content:space-between;gap:8px;font-size:11.5px}"
                + ".note{font-size:11px;color:" + muted + ";line-height:1.45}"
                + "</style></head><body>"
                + "<div class=\"hero\"><div><div class=\"hero-t\">" + (enabled ? "Включён" : "Выключен") + "</div>"
                + "<div class=\"hero-s\">Только для TerraLume · " + (SplitOnly ? "выбранные домены" : "все сайты") + "</div></div>"
                + "<button type=\"button\" class=\"tgl\" onclick=\"post({action:'toggle'})\">" + (enabled ? "Выключить" : "Включить") + "</button></div>"
                + "<div class=\"sec\"><div class=\"ip-row\"><span>IP: " + WebUtility.HtmlEncode(string.IsNullOrEmpty(ipInfo) ? "—" : ipInfo) + "</span>"
                + "<button type=\"button\" class=\"mini\" onclick=\"post({action:'check_ip'})\">Проверить</button></div></div>"
                + msgHtml
                + "<div class=\"sec\"><div class=\"sec-h\"><span>Маршрутизация</span></div>"
                + "<div class=\"seg\">"
                + "<button type=\"button\" class=\"" + (SplitOnly ? "" : "act") + "\" onclick=\"post({action:'set_split',value:false})\">Все сайты</button>"
                + "<button type=\"button\" class=\"" + (SplitOnly ? "act" : "") + "\" onclick=\"post({action:'set_split',value:true})\">Только список</button>"
                + "</div>"
                + "<textarea id=\"doms\" placeholder=\"По одному домену на строку, например:&#10;youtube.com&#10;googlevideo.com&#10;gemini.google.com&#10;chatgpt.com\">" + WebUtility.HtmlEncode(SplitDomainsText ?? "") + "</textarea>"
                + "<button type=\"button\" class=\"btn\" onclick=\"post({action:'save_domains',text:document.getElementById('doms').value})\">Сохранить список</button>"
                + "</div>"
                + "<div class=\"sec\"><div class=\"sec-h\"><span>Ваш сервер</span><div style=\"display:flex;gap:4px\">"
                + "<button type=\"button\" class=\"mini\" onclick=\"post({action:'ping_all'})\">Ping</button>"
                + "<button type=\"button\" class=\"mini\" onclick=\"post({action:'pick_fast'})\">Быстрый</button>"
                + "</div></div>" + listSb.ToString() + "</div>"
                + "<div class=\"sec\"><div class=\"sec-h\"><span>Добавить прокси</span></div>"
                + "<div class=\"row\"><select id=\"proto\" style=\"width:98px\"><option value=\"socks5\">SOCKS5</option><option value=\"http\">HTTP</option></select>"
                + "<input id=\"addr\" placeholder=\"user:pass@host:port\"></div>"
                + "<div class=\"row\"><input id=\"nm\" placeholder=\"Название (например, NL)\"></div>"
                + "<button type=\"button\" class=\"btn\" onclick=\"post({action:'add',proto:document.getElementById('proto').value,addr:document.getElementById('addr').value.trim(),name:document.getElementById('nm').value.trim()})\">Добавить</button></div>"
                + "<div class=\"sec\"><div class=\"sec-h\"><span>Импорт по ссылке</span></div>"
                + "<div class=\"row\"><input id=\"subUrl\" value=\"" + WebUtility.HtmlEncode(subUrl ?? "") + "\" placeholder=\"https://…/proxies.txt\">"
                + "<button type=\"button\" class=\"mini\" onclick=\"post({action:'import_url',url:document.getElementById('subUrl').value.trim()})\">OK</button></div></div>"
                + "<div class=\"note\">Для доступа к региональным сервисам нужен ваш собственный SOCKS5/HTTP сервер в поддерживаемой стране. Без сервера TerraLume не направляет трафик через сторонние бесплатные прокси.</div>"
                + "<script>function post(o){if(window.chrome&&window.chrome.webview)window.chrome.webview.postMessage(JSON.stringify(o));}</script>"
                + "</body></html>";
        }
    }

    internal sealed class VpnSidePanel : System.Windows.Forms.Panel
    {
        public event Action CloseRequested;
        public event Action<bool> RouteStateChanged;
        public event Action<string> OpenUrlInTabRequested;

        private readonly System.Windows.Forms.Panel _header;
        private readonly System.Windows.Forms.Label _title;
        private readonly System.Windows.Forms.Button _closeBtn;
        private Microsoft.Web.WebView2.WinForms.WebView2 _view;
        private Microsoft.Web.WebView2.Core.CoreWebView2Environment _env;
        private LocalProxyBridge _bridge;
        private AppSettings _cfg;
        private List<ProxyServer> _servers = new List<ProxyServer>();
        private string _ipInfo = "";
        private string _statusMsg = "";
        private Dictionary<string, bool> _siteChecks;
        private bool _ready;
        private bool _dark;
        private System.Drawing.Color _accent = System.Drawing.Color.FromArgb(15, 118, 110);

        public VpnSidePanel()
        {
            Width = 340;
            Dock = System.Windows.Forms.DockStyle.Left;
            Visible = false;

            _header = new System.Windows.Forms.Panel();
            _header.Dock = System.Windows.Forms.DockStyle.Top;
            _header.Height = 40;
            _header.Paint += delegate (object s, System.Windows.Forms.PaintEventArgs e)
            {
                System.Drawing.Color line = _dark ? System.Drawing.Color.FromArgb(60, 64, 67) : System.Drawing.Color.FromArgb(229, 231, 235);
                using (System.Drawing.Pen p = new System.Drawing.Pen(line, 1))
                    e.Graphics.DrawLine(p, 0, _header.Height - 1, _header.Width, _header.Height - 1);
            };

            _title = new System.Windows.Forms.Label();
            _title.Location = new System.Drawing.Point(14, 0);
            _title.Height = 40;
            _title.Width = 220;
            _title.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            _title.Font = new System.Drawing.Font("Segoe UI", 9.8f, System.Drawing.FontStyle.Bold);
            _title.Text = "VPN / Прокси";

            _closeBtn = new System.Windows.Forms.Button();
            _closeBtn.Text = "×";
            _closeBtn.Size = new System.Drawing.Size(28, 28);
            _closeBtn.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            _closeBtn.FlatAppearance.BorderSize = 0;
            _closeBtn.Font = new System.Drawing.Font("Segoe UI", 12.5f);
            _closeBtn.Cursor = System.Windows.Forms.Cursors.Hand;
            _closeBtn.Anchor = System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right;
            _closeBtn.Click += delegate { if (CloseRequested != null) CloseRequested(); };

            _header.Resize += delegate { _closeBtn.Location = new System.Drawing.Point(_header.Width - 36, 6); };
            _header.Controls.Add(_title);
            _header.Controls.Add(_closeBtn);
            Controls.Add(_header);
            _closeBtn.Location = new System.Drawing.Point(Width - 36, 6);
        }

        public void Initialize(LocalProxyBridge bridge, AppSettings cfg, List<ProxyServer> servers)
        {
            _bridge = bridge;
            _cfg = cfg;
            _servers = servers ?? new List<ProxyServer>();
            ApplyRoute();
        }

        public void SetEnvironment(Microsoft.Web.WebView2.Core.CoreWebView2Environment env)
        {
            _env = env;
        }

        public void ApplyTheme(bool dark, System.Drawing.Color accent)
        {
            _dark = dark;
            _accent = accent;
            System.Drawing.Color bg = dark ? System.Drawing.Color.FromArgb(32, 33, 36) : System.Drawing.Color.White;
            System.Drawing.Color hdrBg = dark ? System.Drawing.Color.FromArgb(41, 42, 45) : System.Drawing.Color.FromArgb(248, 249, 250);
            System.Drawing.Color fg = dark ? System.Drawing.Color.FromArgb(232, 234, 237) : System.Drawing.Color.FromArgb(32, 33, 36);
            System.Drawing.Color hover = dark ? System.Drawing.Color.FromArgb(62, 65, 70) : System.Drawing.Color.FromArgb(232, 234, 237);

            BackColor = bg;
            _header.BackColor = hdrBg;
            _title.ForeColor = fg;
            _closeBtn.BackColor = hdrBg;
            _closeBtn.ForeColor = fg;
            _closeBtn.FlatAppearance.MouseOverBackColor = hover;
            _header.Invalidate();
            Render();
        }

        public async Task ShowPanelAsync()
        {
            Visible = true;
            if (_view == null && _env != null)
            {
                _view = new Microsoft.Web.WebView2.WinForms.WebView2();
                _view.Dock = System.Windows.Forms.DockStyle.Fill;
                _view.DefaultBackgroundColor = _dark ? System.Drawing.Color.FromArgb(32, 33, 36) : System.Drawing.Color.White;
                Controls.Add(_view);
                _view.BringToFront();
                await _view.EnsureCoreWebView2Async(_env);
                if (IsDisposed || _view.IsDisposed) return;
                _ready = true;
                _view.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
                _view.CoreWebView2.Settings.AreDevToolsEnabled = false;
                _view.CoreWebView2.Settings.IsStatusBarEnabled = false;
                _view.CoreWebView2.WebMessageReceived += delegate (object s, Microsoft.Web.WebView2.Core.CoreWebView2WebMessageReceivedEventArgs args)
                {
                    OnMessage(args.TryGetWebMessageAsString());
                };
            }
            Render();
        }

        public void HidePanel()
        {
            Visible = false;
        }

        private ProxyServer FindSelected()
        {
            if (_servers == null || _servers.Count == 0) return null;
            for (int i = 0; i < _servers.Count; i++)
            {
                if (string.Equals(_servers[i].Id, ProxyStore.SelectedId, StringComparison.OrdinalIgnoreCase))
                    return _servers[i];
            }
            ProxyStore.SelectedId = _servers[0].Id;
            return _servers[0];
        }

        private void ApplyRoute()
        {
            ProxyServer sel = FindSelected();
            if (ProxyStore.Enabled && sel == null)
                ProxyStore.Enabled = false;
            string[] doms = ProxyStore.ParseDomainList(ProxyStore.SplitDomainsText);
            if (_bridge != null)
                _bridge.SetRoute(ProxyStore.Enabled, sel, ProxyStore.SplitOnly, doms);
            ProxyStore.Save(_servers);
            if (RouteStateChanged != null)
                RouteStateChanged(ProxyStore.Enabled);
        }

        private void Render()
        {
            if (!_ready || _view == null || _view.IsDisposed) return;
            bool warp = ProxyStore.IsWarpListening();
            bool warpInst = !string.IsNullOrEmpty(ProxyStore.FindWarpCli());
            _view.CoreWebView2.NavigateToString(
                ProxyStore.RenderVpnPanelHtml(_cfg, ProxyStore.Enabled, ProxyStore.SelectedId, _servers, ProxyStore.SubUrl, _ipInfo, _statusMsg, warp, warpInst, _siteChecks));
        }

        private void OnMessage(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return;
            try
            {
                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> msg = js.DeserializeObject(raw) as Dictionary<string, object>;
                if (msg == null) return;
                object oAct;
                string act = msg.TryGetValue("action", out oAct) ? Convert.ToString(oAct) : "";
                _statusMsg = "";

                if (act == "set_split")
                {
                    object oVal;
                    ProxyStore.SplitOnly = msg.TryGetValue("value", out oVal) && Convert.ToBoolean(oVal);
                    ApplyRoute();
                    Render();
                    return;
                }

                if (act == "save_domains")
                {
                    object oTxt;
                    ProxyStore.SplitDomainsText = msg.TryGetValue("text", out oTxt) ? (Convert.ToString(oTxt) ?? "") : "";
                    ApplyRoute();
                    string[] parsed = ProxyStore.ParseDomainList(ProxyStore.SplitDomainsText);
                    _statusMsg = "Сохранено доменов: " + parsed.Length + ".";
                    Render();
                    return;
                }

                if (act == "toggle")
                {
                    if (!ProxyStore.Enabled)
                    {
                        if (FindSelected() == null)
                        {
                            _statusMsg = "Сначала добавьте или выберите сервер.";
                            Render();
                            return;
                        }
                        ProxyStore.Enabled = true;
                    }
                    else
                    {
                        ProxyStore.Enabled = false;
                    }
                    ApplyRoute();
                    Render();
                    return;
                }

                if (act == "select")
                {
                    object oId;
                    ProxyStore.SelectedId = msg.TryGetValue("id", out oId) ? Convert.ToString(oId) : "";
                    ApplyRoute();
                    Render();
                    return;
                }

                if (act == "delete")
                {
                    object oId;
                    string id = msg.TryGetValue("id", out oId) ? Convert.ToString(oId) : "";
                    for (int i = _servers.Count - 1; i >= 0; i--)
                        if (_servers[i].Id == id) _servers.RemoveAt(i);
                    ApplyRoute();
                    Render();
                    return;
                }

                if (act == "add")
                {
                    object oProto, oAddr, oName;
                    string proto = msg.TryGetValue("proto", out oProto) ? Convert.ToString(oProto) : "socks5";
                    string addr = msg.TryGetValue("addr", out oAddr) ? Convert.ToString(oAddr).Trim() : "";
                    string name = msg.TryGetValue("name", out oName) ? Convert.ToString(oName).Trim() : "";
                    ProxyServer ps = ProxyStore.ParseLine(addr, proto);
                    if (ps == null)
                    {
                        _statusMsg = "Неверный формат. Пример: 1.2.3.4:1080 или user:pass@1.2.3.4:1080";
                        Render();
                        return;
                    }
                    if (!string.IsNullOrEmpty(name)) ps.Name = name;
                    _servers.Add(ps);
                    ProxyStore.SelectedId = ps.Id;
                    ApplyRoute();
                    _statusMsg = "Сервер добавлен.";
                    Render();
                    return;
                }

                if (act == "open_warp_site")
                {
                    if (OpenUrlInTabRequested != null)
                        OpenUrlInTabRequested("https://one.one.one.one/");
                    return;
                }

                if (act == "check_sites")
                {
                    _statusMsg = "Проверяем доступ к YouTube, Gemini, ChatGPT…";
                    Render();
                    int port = _bridge != null ? _bridge.Port : 0;
                    Task.Factory.StartNew(delegate
                    {
                        Dictionary<string, bool> res = ProxyStore.CheckSiteAccess(port);
                        if (IsDisposed) return;
                        BeginInvoke((Action)(delegate
                        {
                            _siteChecks = res;
                            _statusMsg = "Проверка доступности завершена.";
                            Render();
                        }));
                    });
                    return;
                }

                if (act == "use_warp")
                {
                    ProxyServer existing = null;
                    for (int i = 0; i < _servers.Count; i++)
                    {
                        if (_servers[i].Host == "127.0.0.1" && _servers[i].Port == 40000)
                        {
                            existing = _servers[i];
                            break;
                        }
                    }
                    if (existing == null)
                    {
                        existing = new ProxyServer
                        {
                            Name = "Cloudflare WARP",
                            Protocol = "socks5",
                            Host = "127.0.0.1",
                            Port = 40000
                        };
                        _servers.Insert(0, existing);
                    }
                    ProxyStore.SelectedId = existing.Id;

                    string warpCli = ProxyStore.FindWarpCli();
                    if (!ProxyStore.IsWarpListening() && !string.IsNullOrEmpty(warpCli))
                    {
                        _statusMsg = "Запускаем Cloudflare WARP в режиме прокси…";
                        Render();
                        Task.Factory.StartNew(delegate
                        {
                            ProxyStore.RunWarpCli(warpCli, "--accept-tos mode proxy");
                            ProxyStore.RunWarpCli(warpCli, "--accept-tos proxy port 40000");
                            ProxyStore.RunWarpCli(warpCli, "--accept-tos connect");
                            bool ok = false;
                            for (int k = 0; k < 12; k++)
                            {
                                System.Threading.Thread.Sleep(400);
                                if (ProxyStore.IsWarpListening()) { ok = true; break; }
                            }
                            if (IsDisposed) return;
                            BeginInvoke((Action)(delegate
                            {
                                ProxyStore.Enabled = ok;
                                ApplyRoute();
                                _statusMsg = ok
                                    ? "Cloudflare WARP подключён (127.0.0.1:40000)."
                                    : "Не удалось запустить WARP на :40000. Откройте приложение WARP и войдите.";
                                Render();
                            }));
                        });
                        return;
                    }

                    bool listening = ProxyStore.IsWarpListening();
                    ProxyStore.Enabled = listening;
                    ApplyRoute();
                    _statusMsg = listening
                        ? "Подключено к Cloudflare WARP (127.0.0.1:40000)."
                        : "WARP не установлен. Нажмите «Скачать WARP» или добавьте свой SOCKS5/HTTP сервер.";
                    Render();
                    return;
                }

                if (act == "ping_all" || act == "pick_fast")
                {
                    _statusMsg = "Проверяем серверы…";
                    Render();
                    bool pickFast = (act == "pick_fast");
                    Task.Factory.StartNew(delegate
                    {
                        ProxyStore.PingAll(_servers);
                        if (IsDisposed) return;
                        BeginInvoke((Action)(delegate
                        {
                            if (pickFast)
                            {
                                ProxyServer best = null;
                                for (int i = 0; i < _servers.Count; i++)
                                {
                                    if (_servers[i].Alive && _servers[i].PingMs >= 0)
                                    {
                                        if (best == null || _servers[i].PingMs < best.PingMs)
                                            best = _servers[i];
                                    }
                                }
                                if (best != null)
                                {
                                    ProxyStore.SelectedId = best.Id;
                                    ProxyStore.Enabled = true;
                                    ApplyRoute();
                                    _statusMsg = "Выбран самый быстрый: " + best.Name + " (" + best.PingMs + " мс).";
                                }
                                else
                                {
                                    _statusMsg = "Живых серверов не найдено.";
                                }
                            }
                            else
                            {
                                _statusMsg = "Проверка завершена.";
                            }
                            Render();
                        }));
                    });
                    return;
                }

                if (act == "check_ip")
                {
                    _ipInfo = "проверяем…";
                    Render();
                    int port = _bridge != null ? _bridge.Port : 0;
                    Task.Factory.StartNew(delegate
                    {
                        string res = ProxyStore.FetchCurrentIpInfo(port);
                        if (IsDisposed) return;
                        BeginInvoke((Action)(delegate
                        {
                            _ipInfo = res;
                            Render();
                        }));
                    });
                    return;
                }

                if (act == "import_url")
                {
                    object oUrl;
                    string url = msg.TryGetValue("url", out oUrl) ? Convert.ToString(oUrl).Trim() : "";
                    ProxyStore.SubUrl = url;
                    _statusMsg = "Загружаем список…";
                    Render();
                    Task.Factory.StartNew(delegate
                    {
                        string err;
                        List<ProxyServer> added = ProxyStore.ImportFromUrl(url, out err);
                        if (IsDisposed) return;
                        BeginInvoke((Action)(delegate
                        {
                            if (added.Count > 0)
                            {
                                _servers.AddRange(added);
                                ProxyStore.Save(_servers);
                                _statusMsg = "Добавлено серверов: " + added.Count + ". Нажмите Ping или Быстрый.";
                            }
                            else
                            {
                                _statusMsg = err;
                            }
                            Render();
                        }));
                    });
                }
            }
            catch { }
        }
    }

    internal static class ProxyGeneratorClient
    {
        private const string BaseRaw = "https://raw.githubusercontent.com/proxygenerator1/ProxyGenerator/main/";
        private static readonly object CacheLock = new object();
        private static readonly string CacheFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TerraLume", "proxy_cache.json");
        private static List<ProxyServer> _cachedCandidates = new List<ProxyServer>();
        private static List<ProxyServer> _lastWorking = new List<ProxyServer>();
        private static DateTime _cacheExpires = DateTime.MinValue;
        private static bool _diskLoaded;
        private static int _warmupStarted;

        public static void WarmUpInBackground()
        {
            if (Interlocked.Exchange(ref _warmupStarted, 1) != 0) return;
            Task.Factory.StartNew(delegate
            {
                try { EnsureDiskLoaded(); FetchCandidates(false); } catch { }
            });
        }

        private static void EnsureDiskLoaded()
        {
            lock (CacheLock)
            {
                if (_diskLoaded) return;
                _diskLoaded = true;
                try
                {
                    if (!File.Exists(CacheFile)) return;
                    string json = File.ReadAllText(CacheFile, Encoding.UTF8);
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    Dictionary<string, object> root = js.DeserializeObject(json) as Dictionary<string, object>;
                    if (root == null) return;
                    object oExp;
                    if (root.TryGetValue("exp", out oExp) && oExp != null)
                    {
                        long ticks;
                        if (long.TryParse(Convert.ToString(oExp), out ticks))
                            _cacheExpires = new DateTime(ticks, DateTimeKind.Utc);
                    }
                    object oWork;
                    if (root.TryGetValue("working", out oWork) && oWork is object[])
                    {
                        object[] arr = (object[])oWork;
                        for (int i = 0; i < arr.Length; i++)
                        {
                            ProxyServer ps = ProxyStore.ParseLine(Convert.ToString(arr[i]), "https");
                            if (ps != null) { ps.Name = "PG " + ps.Protocol.ToUpperInvariant(); _lastWorking.Add(ps); }
                        }
                    }
                    object oCands;
                    if (DateTime.UtcNow < _cacheExpires && root.TryGetValue("cands", out oCands) && oCands is object[])
                    {
                        object[] arr = (object[])oCands;
                        for (int i = 0; i < arr.Length; i++)
                        {
                            ProxyServer ps = ProxyStore.ParseLine(Convert.ToString(arr[i]), "https");
                            if (ps != null) { ps.Name = "PG " + ps.Protocol.ToUpperInvariant(); _cachedCandidates.Add(ps); }
                        }
                    }
                }
                catch { }
            }
        }

        private static void SaveDiskCache()
        {
            try
            {
                List<string> workArr = new List<string>();
                List<string> candArr = new List<string>();
                long expTicks;
                lock (CacheLock)
                {
                    expTicks = _cacheExpires.Ticks;
                    int wn = Math.Min(8, _lastWorking.Count);
                    for (int i = 0; i < wn; i++)
                        workArr.Add(_lastWorking[i].Protocol + "://" + _lastWorking[i].Host + ":" + _lastWorking[i].Port);
                    int cn = Math.Min(160, _cachedCandidates.Count);
                    for (int i = 0; i < cn; i++)
                        candArr.Add(_cachedCandidates[i].Protocol + "://" + _cachedCandidates[i].Host + ":" + _cachedCandidates[i].Port);
                }
                string dir = Path.GetDirectoryName(CacheFile);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                Dictionary<string, object> root = new Dictionary<string, object>();
                root["exp"] = expTicks.ToString();
                root["working"] = workArr.ToArray();
                root["cands"] = candArr.ToArray();
                File.WriteAllText(CacheFile, new JavaScriptSerializer().Serialize(root), Encoding.UTF8);
            }
            catch { }
        }

        private static void RememberWorking(List<ProxyServer> fresh)
        {
            if (fresh == null || fresh.Count == 0) return;
            lock (CacheLock)
            {
                List<ProxyServer> merged = new List<ProxyServer>();
                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < fresh.Count; i++)
                {
                    string key = fresh[i].Protocol + "://" + fresh[i].Host + ":" + fresh[i].Port;
                    if (seen.Add(key)) merged.Add(fresh[i]);
                }
                for (int i = 0; i < _lastWorking.Count && merged.Count < 8; i++)
                {
                    string key = _lastWorking[i].Protocol + "://" + _lastWorking[i].Host + ":" + _lastWorking[i].Port;
                    if (seen.Add(key)) merged.Add(_lastWorking[i]);
                }
                _lastWorking = merged;
            }
            Task.Factory.StartNew(delegate { SaveDiskCache(); });
        }

        public static string[] GetSmartBypassDomains()
        {
            List<string> all = new List<string>();
            all.AddRange(ProxyStore.PresetYouTube);
            all.AddRange(ProxyStore.PresetDiscord);
            all.AddRange(ProxyStore.PresetAi);
            all.AddRange(ProxyStore.PresetSocial);
            return all.ToArray();
        }

        private static string DownloadText(string url, int timeoutMs)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.UserAgent = "TerraLume/0.1";
                req.Proxy = null;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return sr.ReadToEnd();
            }
            catch { return ""; }
        }

        private static HashSet<string> ParseAddrSet(string txt)
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(txt)) return set;
            string[] lines = txt.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string ln = lines[i].Trim();
                if (ln.Length > 3 && !ln.StartsWith("#") && ln.IndexOf(':') > 0)
                    set.Add(ln);
            }
            return set;
        }

        private static List<ProxyServer> FetchCandidates(bool forceRefresh)
        {
            EnsureDiskLoaded();
            lock (CacheLock)
            {
                if (!forceRefresh && _cachedCandidates.Count > 0 && DateTime.UtcNow < _cacheExpires)
                    return new List<ProxyServer>(_cachedCandidates);
            }

            string[] protos = new string[] { "socks5", "http", "https" };
            string[] msTxt = new string[3];
            string[] ytTxt = new string[3];

            List<Task> dlTasks = new List<Task>(6);
            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                string pr = protos[i];
                dlTasks.Add(Task.Factory.StartNew(delegate { msTxt[idx] = DownloadText(BaseRaw + "MostStable/" + pr + ".txt", 3000); }));
                dlTasks.Add(Task.Factory.StartNew(delegate { ytTxt[idx] = DownloadText(BaseRaw + "ForSites/youtube.com/" + pr + ".txt", 3000); }));
            }
            Task.WaitAll(dlTasks.ToArray(), 3500);

            List<ProxyServer> result = new List<ProxyServer>();
            Random rng = new Random();
            for (int i = 0; i < 3; i++)
            {
                string pr = protos[i];
                HashSet<string> msSet = ParseAddrSet(msTxt[i]);
                HashSet<string> ytSet = ParseAddrSet(ytTxt[i]);
                List<string> picked = new List<string>();
                if (msSet.Count > 0 && ytSet.Count > 0)
                {
                    foreach (string a in msSet)
                        if (ytSet.Contains(a)) picked.Add(a);
                }
                if (picked.Count == 0 && msSet.Count > 0)
                    picked.AddRange(msSet);
                else if (picked.Count == 0 && ytSet.Count > 0)
                    picked.AddRange(ytSet);

                // Перемешиваем большой https-список, чтобы не упираться в одни и те же первые IP
                for (int j = picked.Count - 1; j > 0; j--)
                {
                    int k = rng.Next(j + 1);
                    string tmp = picked[j]; picked[j] = picked[k]; picked[k] = tmp;
                }

                int cap = (pr == "https") ? 84 : 36;
                int take = Math.Min(cap, picked.Count);
                for (int j = 0; j < take; j++)
                {
                    ProxyServer ps = ProxyStore.ParseLine(pr + "://" + picked[j], pr);
                    if (ps != null)
                    {
                        ps.Name = "PG " + pr.ToUpperInvariant();
                        result.Add(ps);
                    }
                }
            }

            if (result.Count > 0)
            {
                lock (CacheLock)
                {
                    _cachedCandidates = new List<ProxyServer>(result);
                    _cacheExpires = DateTime.UtcNow.AddMinutes(20);
                }
                Task.Factory.StartNew(delegate { SaveDiskCache(); });
            }
            return result;
        }

        private static bool TestProxyOnYouTube(ProxyServer cand, int timeoutMs, out int latencyMs)
        {
            latencyMs = -1;
            TcpClient upstream = null;
            SslStream ytSsl = null;
            try
            {
                Stopwatch sw = Stopwatch.StartNew();
                Stream uStream;
                upstream = LocalProxyBridge.OpenUpstreamViaProxy(
                    cand, "www.youtube.com", 443, true, "", "www.youtube.com:443", 0, null, 0, null, timeoutMs, out uStream);
                int rem = Math.Max(500, timeoutMs - (int)sw.ElapsedMilliseconds);
                ytSsl = new SslStream(uStream, false);
                ytSsl.ReadTimeout = rem;
                ytSsl.WriteTimeout = rem;
                ytSsl.AuthenticateAsClient("www.youtube.com", null, SslProtocols.Tls12, false);
                byte[] req = Encoding.ASCII.GetBytes(
                    "HEAD /favicon.ico HTTP/1.1\r\nHost: www.youtube.com\r\nUser-Agent: Mozilla/5.0\r\nConnection: close\r\n\r\n");
                ytSsl.Write(req, 0, req.Length);
                ytSsl.Flush();
                byte[] buf = new byte[128];
                int n = ytSsl.Read(buf, 0, buf.Length);
                if (n > 12)
                {
                    string status = Encoding.ASCII.GetString(buf, 0, Math.Min(n, 32));
                    if (status.StartsWith("HTTP/1.") && (status.Contains(" 200") || status.Contains(" 204") || status.Contains(" 301") || status.Contains(" 302")))
                    {
                        sw.Stop();
                        latencyMs = (int)sw.ElapsedMilliseconds;
                        return true;
                    }
                }
            }
            catch { }
            finally
            {
                try { if (ytSsl != null) ytSsl.Dispose(); } catch { }
                try { if (upstream != null) upstream.Close(); } catch { }
            }
            return false;
        }

        private static List<ProxyServer> ProbeWorkingFast(List<ProxyServer> candidates, int maxWorkers, int timeoutMs, int wantCount, int graceAfterFirstMs, int maxTotalMs)
        {
            List<ProxyServer> working = new List<ProxyServer>();
            if (candidates == null || candidates.Count == 0) return working;

            object wlk = new object();
            int nextTest = 0;
            int doneWorkers = 0;
            int totalWorkers = Math.Min(maxWorkers, candidates.Count);
            ManualResetEventSlim firstHit = new ManualResetEventSlim(false);
            ManualResetEventSlim enoughHit = new ManualResetEventSlim(false);

            for (int w = 0; w < totalWorkers; w++)
            {
                Task.Factory.StartNew(delegate
                {
                    try
                    {
                        while (true)
                        {
                            if (enoughHit.IsSet) break;
                            int i = Interlocked.Increment(ref nextTest) - 1;
                            if (i >= candidates.Count) break;
                            ProxyServer cand = candidates[i];
                            int lat;
                            if (TestProxyOnYouTube(cand, timeoutMs, out lat))
                            {
                                cand.PingMs = lat;
                                cand.Alive = true;
                                int cnt;
                                lock (wlk)
                                {
                                    working.Add(cand);
                                    cnt = working.Count;
                                }
                                if (cnt == 1) firstHit.Set();
                                if (cnt >= wantCount) { enoughHit.Set(); break; }
                            }
                        }
                    }
                    finally
                    {
                        if (Interlocked.Increment(ref doneWorkers) >= totalWorkers)
                        {
                            firstHit.Set();
                            enoughHit.Set();
                        }
                    }
                });
            }

            if (firstHit.Wait(maxTotalMs))
            {
                bool haveOne;
                lock (wlk) { haveOne = working.Count > 0; }
                if (haveOne && !enoughHit.IsSet && graceAfterFirstMs > 0)
                    enoughHit.Wait(graceAfterFirstMs);
            }
            enoughHit.Set();

            lock (wlk)
            {
                List<ProxyServer> snap = new List<ProxyServer>(working);
                snap.Sort(delegate (ProxyServer a, ProxyServer b) { return a.PingMs.CompareTo(b.PingMs); });
                return snap;
            }
        }

        public static List<ProxyServer> FindWorkingFastest(out string error)
        {
            error = "";
            EnsureDiskLoaded();

            // 0) Горячий старт: сначала мгновенно проверяем последние рабочие прокси (если есть)
            List<ProxyServer> hot;
            lock (CacheLock) { hot = new List<ProxyServer>(_lastWorking); }
            if (hot.Count > 0)
            {
                List<ProxyServer> fastHot = ProbeWorkingFast(hot, Math.Min(8, hot.Count), 1600, 3, 250, 1750);
                if (fastHot.Count > 0)
                {
                    RememberWorking(fastHot);
                    return fastHot;
                }
            }

            List<ProxyServer> cands = FetchCandidates(false);
            if (cands.Count == 0)
            {
                error = "Не удалось загрузить список ProxyGenerator.";
                return new List<ProxyServer>();
            }

            // 1) Сверхбыстрый параллельный TCP-пинг (64 потока, 650 мс, ранний выход при 28 живых или через 1.8 с)
            List<ProxyServer> alive = new List<ProxyServer>();
            object lk = new object();
            int nextIdx = 0;
            int donePing = 0;
            int workers = Math.Min(64, cands.Count);
            ManualResetEventSlim pingDone = new ManualResetEventSlim(false);
            for (int w = 0; w < workers; w++)
            {
                Task.Factory.StartNew(delegate
                {
                    try
                    {
                        while (true)
                        {
                            if (pingDone.IsSet) break;
                            int i = Interlocked.Increment(ref nextIdx) - 1;
                            if (i >= cands.Count) break;
                            ProxyServer s = cands[i];
                            Stopwatch sw = Stopwatch.StartNew();
                            try
                            {
                                using (TcpClient tcp = new TcpClient())
                                {
                                    IAsyncResult ar = tcp.BeginConnect(s.Host, s.Port, null, null);
                                    if (ar.AsyncWaitHandle.WaitOne(650) && tcp.Connected)
                                    {
                                        tcp.EndConnect(ar);
                                        sw.Stop();
                                        s.Alive = true;
                                        s.PingMs = (int)sw.ElapsedMilliseconds;
                                        int ac;
                                        lock (lk) { alive.Add(s); ac = alive.Count; }
                                        if (ac >= 28) { pingDone.Set(); break; }
                                    }
                                }
                            }
                            catch { }
                        }
                    }
                    finally
                    {
                        if (Interlocked.Increment(ref donePing) >= workers)
                            pingDone.Set();
                    }
                });
            }
            pingDone.Wait(1800);
            pingDone.Set();

            List<ProxyServer> aliveSnap;
            lock (lk) { aliveSnap = new List<ProxyServer>(alive); }
            if (aliveSnap.Count == 0)
            {
                error = "Ни один сервер ProxyGenerator не ответил.";
                return new List<ProxyServer>();
            }

            aliveSnap.Sort(delegate (ProxyServer a, ProxyServer b) { return a.PingMs.CompareTo(b.PingMs); });
            int testLimit = Math.Min(24, aliveSnap.Count);
            List<ProxyServer> top = aliveSnap.GetRange(0, testLimit);

            // 2) Прямая параллельная TLS-проверка на YouTube (16 потоков, без создания TcpListener!)
            List<ProxyServer> working = ProbeWorkingFast(top, 16, 2000, 3, 400, 3200);
            if (working.Count == 0)
            {
                error = "Рабочий прокси для YouTube не найден — попробуйте ещё раз.";
                return new List<ProxyServer>();
            }

            RememberWorking(working);
            return working;
        }
    }

    internal sealed class VpnPopover : System.Windows.Forms.Form
    {
        public event Action<bool> RouteStateChanged;

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWCP_ROUND = 2;

        private readonly System.Windows.Forms.Timer _animTimer;
        private Microsoft.Web.WebView2.WinForms.WebView2 _view;
        private Microsoft.Web.WebView2.Core.CoreWebView2Environment _env;
        private LocalProxyBridge _bridge;
        private AppSettings _cfg;
        private List<ProxyServer> _servers = new List<ProxyServer>();
        private List<ProxyServer> _autoPool = new List<ProxyServer>();
        private ProxyServer _activeAuto;
        private bool _autoEnabled;
        private bool _smartBypass = true; // По умолчанию: только YouTube/Discord/AI/Соцсети (RU и банки напрямую)
        private bool _customOpen;
        private string _statusMsg = "";
        private bool _statusErr;
        private bool _ready;
        private bool _busy;
        private int _tick;
        private bool _opening;
        private bool _shown;
        private int _anchorX;
        private int _targetY;
        private int _curPopH = 248;
        private const int PopW = 324;
        private const int MinAnimH = 44;
        private const int TotalTicks = 10;

        public bool IsOpen { get { return _shown; } }

        private int GetTargetPopH()
        {
            return _customOpen ? 300 : 248;
        }

        public VpnPopover()
        {
            FormBorderStyle = System.Windows.Forms.FormBorderStyle.None;
            StartPosition = System.Windows.Forms.FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = false;
            DoubleBuffered = false; // Важно для DirectComposition WebView2!
            Size = new System.Drawing.Size(PopW, _curPopH);
            _animTimer = new System.Windows.Forms.Timer();
            _animTimer.Interval = 12;
            _animTimer.Tick += OnAnimTick;
            Deactivate += delegate
            {
                if (!_shown || !_opening) return;
                if (_view != null && !_view.IsDisposed && _view.ContainsFocus) return;
                if (Bounds.Contains(System.Windows.Forms.Cursor.Position)) return;
                HideSmooth();
            };
        }

        private void ApplyNativeRoundedCorners()
        {
            try
            {
                int pref = DWMWCP_ROUND;
                DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
            }
            catch { }
        }

        protected override System.Windows.Forms.CreateParams CreateParams
        {
            get
            {
                System.Windows.Forms.CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
                return cp;
            }
        }

        public void Initialize(LocalProxyBridge bridge, AppSettings cfg, List<ProxyServer> servers)
        {
            _bridge = bridge;
            _cfg = cfg;
            _servers = servers ?? new List<ProxyServer>();
        }

        public void SetEnvironment(Microsoft.Web.WebView2.Core.CoreWebView2Environment env)
        {
            _env = env;
        }

        public void ApplyTheme()
        {
            bool dark = _cfg != null && _cfg.IsDark;
            BackColor = dark ? System.Drawing.Color.FromArgb(32, 33, 36) : System.Drawing.Color.White;
            if (_view != null && !_view.IsDisposed)
                _view.DefaultBackgroundColor = BackColor;
            if (_shown) Render();
        }

        public async Task ToggleFromAnchorAsync(System.Windows.Forms.Control anchor, System.Windows.Forms.Form owner)
        {
            if (_shown && _opening)
            {
                HideSmooth();
                return;
            }
            if (owner != null && Owner != owner) Owner = owner;
            _servers = ProxyStore.Load();
            _curPopH = GetTargetPopH();

            System.Drawing.Point pt = anchor.PointToScreen(new System.Drawing.Point(anchor.Width / 2, anchor.Height));
            System.Drawing.Rectangle wa = System.Windows.Forms.Screen.FromControl(anchor).WorkingArea;
            int barBottom = anchor.Parent != null
                ? anchor.Parent.PointToScreen(new System.Drawing.Point(0, anchor.Parent.Height)).Y
                : pt.Y;
            _anchorX = Math.Max(wa.Left + 8, Math.Min(wa.Right - PopW - 8, pt.X - PopW / 2));
            _targetY = Math.Min(wa.Bottom - _curPopH - 8, barBottom + 6);

            bool dark = _cfg != null && _cfg.IsDark;
            BackColor = dark ? System.Drawing.Color.FromArgb(32, 33, 36) : System.Drawing.Color.White;

            if (!IsHandleCreated) CreateHandle();
            ApplyNativeRoundedCorners();

            Bounds = new System.Drawing.Rectangle(_anchorX, _targetY - 6, PopW, MinAnimH);
            if (!Visible) Show();
            else Activate();

            _shown = true;
            _opening = true;
            _tick = 0;
            _animTimer.Start();

            if (_view == null && _env != null)
            {
                _view = new Microsoft.Web.WebView2.WinForms.WebView2();
                _view.Dock = System.Windows.Forms.DockStyle.Fill;
                _view.DefaultBackgroundColor = BackColor;
                Controls.Add(_view);
                _view.BringToFront();
                await _view.EnsureCoreWebView2Async(_env);
                if (IsDisposed || _view.IsDisposed) return;
                _ready = true;
                _view.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
                _view.CoreWebView2.Settings.AreDevToolsEnabled = false;
                _view.CoreWebView2.Settings.IsStatusBarEnabled = false;
                _view.CoreWebView2.WebMessageReceived += delegate (object s, Microsoft.Web.WebView2.Core.CoreWebView2WebMessageReceivedEventArgs args)
                {
                    OnMessage(args.TryGetWebMessageAsString());
                };
            }

            if (_view != null && !_view.IsDisposed)
            {
                _view.Visible = true;
                _view.BringToFront();
            }
            Render();
        }

        public void HideSmooth()
        {
            if (!_shown) return;
            _opening = false;
            _tick = 0;
            _animTimer.Start();
        }

        private void OnAnimTick(object sender, EventArgs e)
        {
            if (IsDisposed || !IsHandleCreated) { _animTimer.Stop(); return; }
            _tick++;
            double t = Math.Min(1.0, (double)_tick / TotalTicks);
            double ease = 1.0 - Math.Pow(1.0 - t, 3.0);
            int targetH = _curPopH;
            if (_opening)
            {
                int h = Math.Max(MinAnimH, (int)Math.Round(MinAnimH + (targetH - MinAnimH) * ease));
                int y = _targetY - (int)Math.Round((1.0 - ease) * 6.0);
                Bounds = new System.Drawing.Rectangle(_anchorX, y, PopW, h);
                if (t >= 1.0)
                {
                    Bounds = new System.Drawing.Rectangle(_anchorX, _targetY, PopW, targetH);
                    _animTimer.Stop();
                    if (_view != null && !_view.IsDisposed) _view.Invalidate();
                }
            }
            else
            {
                int h = Math.Max(MinAnimH, (int)Math.Round(targetH - (targetH - MinAnimH) * ease));
                int y = _targetY - (int)Math.Round(ease * 6.0);
                Bounds = new System.Drawing.Rectangle(_anchorX, y, PopW, h);
                if (t >= 1.0)
                {
                    _animTimer.Stop();
                    _shown = false;
                    bool hadFocus = (ContainsFocus || System.Windows.Forms.Form.ActiveForm == this);
                    if (hadFocus && Owner != null && !Owner.IsDisposed && Owner.Visible)
                    {
                        try { Owner.Activate(); } catch { }
                    }
                    Hide();
                }
            }
        }

        private void SyncWindowHeight()
        {
            int targetH = GetTargetPopH();
            if (targetH == _curPopH) return;
            _curPopH = targetH;
            if (_shown && _opening && !_animTimer.Enabled && IsHandleCreated && !IsDisposed)
            {
                try
                {
                    System.Drawing.Rectangle wa = System.Windows.Forms.Screen.FromControl(this).WorkingArea;
                    int y = Math.Min(_targetY, wa.Bottom - _curPopH - 8);
                    Bounds = new System.Drawing.Rectangle(_anchorX, y, PopW, _curPopH);
                }
                catch { }
            }
        }

        private ProxyServer FindManual()
        {
            if (_servers == null || _servers.Count == 0) return null;
            for (int i = 0; i < _servers.Count; i++)
            {
                ProxyServer s = _servers[i];
                if (s == null || string.IsNullOrEmpty(s.Host) || s.Port <= 0) continue;
                if (s.Host.IndexOf(':') >= 0 && !(s.Host.StartsWith("[") && s.Host.EndsWith("]"))) continue;
                if (string.Equals(s.Id, ProxyStore.SelectedId, StringComparison.OrdinalIgnoreCase))
                    return s;
            }
            for (int i = 0; i < _servers.Count; i++)
            {
                ProxyServer s = _servers[i];
                if (s == null || string.IsNullOrEmpty(s.Host) || s.Port <= 0) continue;
                if (s.Host.IndexOf(':') >= 0 && !(s.Host.StartsWith("[") && s.Host.EndsWith("]"))) continue;
                ProxyStore.SelectedId = s.Id;
                return s;
            }
            return null;
        }

        private void ApplyLiveRoute()
        {
            string[] splitDoms = _smartBypass ? ProxyGeneratorClient.GetSmartBypassDomains() : null;
            if (_autoEnabled && _activeAuto != null)
            {
                ProxyStore.Enabled = true;
                if (_bridge != null)
                {
                    _bridge.SetRoute(true, _activeAuto, _smartBypass, splitDoms);
                    _bridge.SetBackups(_autoPool, _activeAuto);
                }
                if (RouteStateChanged != null) RouteStateChanged(true);
                return;
            }
            ProxyServer manual = FindManual();
            if (ProxyStore.Enabled && manual == null) ProxyStore.Enabled = false;
            if (_bridge != null)
            {
                _bridge.SetRoute(ProxyStore.Enabled, manual, _smartBypass, splitDoms);
                _bridge.SetBackups(_servers, manual);
            }
            ProxyStore.Save(_servers);
            if (RouteStateChanged != null) RouteStateChanged(ProxyStore.Enabled);
        }

        private static string HtmlEsc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }

        private static string FormatServerMasked(ProxyServer ps)
        {
            if (ps == null) return "";
            string prefix = ps.Protocol.ToLowerInvariant() + "://";
            if (!string.IsNullOrEmpty(ps.Username))
                return prefix + "•••@" + ps.Host + ":" + ps.Port;
            return prefix + ps.Host + ":" + ps.Port;
        }

        private string RenderHtml()
        {
            SyncWindowHeight();
            bool dark = _cfg != null && _cfg.IsDark;
            string accent = (_cfg != null && !string.IsNullOrEmpty(_cfg.Accent)) ? _cfg.Accent : "#0F766E";
            string accent2 = (_cfg != null && !string.IsNullOrEmpty(_cfg.EffectiveAccent2)) ? _cfg.EffectiveAccent2 : accent;
            string bg = dark ? "#202124" : "#FFFFFF";
            string card = dark ? "#2B2D31" : "#F3F4F6";
            string border = dark ? "#3E4147" : "#E2E8F0";
            string fg = dark ? "#F1F3F5" : "#1F2937";
            string muted = dark ? "#9AA0A6" : "#64748B";

            ProxyServer manual = FindManual();
            bool on = _autoEnabled || (ProxyStore.Enabled && manual != null);
            ProxyServer cur = _autoEnabled ? ((_bridge != null && _bridge.ActiveServer != null) ? _bridge.ActiveServer : _activeAuto) : manual;

            string statusText = _busy ? "Подбор…" : (on ? "Включён" : "Выключен");
            string statusCol = _busy ? "#F59E0B" : (on ? "#10B981" : muted);
            string powerText = _busy ? "Ищу быстрый прокси…" : (on ? "Выключить" : "Включить");
            string powerBg = on ? "#10B981" : accent;
            string msgCol = _statusErr ? "#F87171" : muted;
            string curVal = manual != null ? FormatServerMasked(manual) : "";

            string hint = _statusMsg;
            if (string.IsNullOrEmpty(hint))
            {
                if (on && cur != null)
                {
                    string extra = (_autoEnabled && _autoPool.Count > 1) ? (" · Резерв: " + (_autoPool.Count - 1)) : "";
                    hint = cur.Protocol.ToUpperInvariant() + " " + cur.Host + ":" + cur.Port + (cur.PingMs >= 0 ? (" · " + cur.PingMs + " мс") : "") + extra;
                }
                else if (manual != null)
                {
                    hint = "Свой прокси: " + manual.Host + ":" + manual.Port;
                }
                else
                {
                    hint = "Авто: ProxyGenerator (MostStable)";
                }
            }

            string customHtml = _customOpen
                ? "<form class=\"row\" onsubmit=\"event.preventDefault();save();\">"
                  + "<input class=\"in\" id=\"px\" type=\"text\" autocomplete=\"off\" spellcheck=\"false\" placeholder=\"socks5://, https:// или http://ip:port\" value=\"" + HtmlEsc(curVal) + "\">"
                  + "<button type=\"submit\" class=\"sv\">OK</button>" + (manual != null ? "<button type=\"button\" class=\"sv\" style=\"background:" + card + ";color:" + fg + ";border:1px solid " + border + "\" title=\"Сбросить на авто\" onclick=\"post({action:'save',value:''});\">×</button>" : "")
                  + "</form>"
                : "";

            return "<!DOCTYPE html><html lang=\"ru\"><head><meta charset=\"utf-8\"><style>"
                + "*{box-sizing:border-box;margin:0;padding:0}"
                + "html,body{height:100%;overflow:hidden;background:" + bg + ";color:" + fg + ";font-family:\"Segoe UI\",system-ui,sans-serif;user-select:none}"
                + "body{display:flex;flex-direction:column;padding:16px 18px;gap:12px}"
                + ".hd{display:flex;align-items:center;justify-content:space-between}"
                + ".hd-l{display:flex;align-items:center;gap:9px;font-size:16px;font-weight:700}"
                + ".hd-ic{width:28px;height:28px;border-radius:9px;background:color-mix(in srgb," + statusCol + " 18%,transparent);color:" + statusCol + ";display:flex;align-items:center;justify-content:center}"
                + ".pill{display:inline-flex;align-items:center;gap:6px;padding:4px 10px;border-radius:12px;background:" + card + ";border:1px solid " + border + ";font-size:11.5px;font-weight:600;color:" + statusCol + "}"
                + ".dot{width:7px;height:7px;border-radius:50%;background:" + statusCol + "}"
                + ".power{width:100%;height:56px;flex:0 0 56px;border:none;border-radius:18px;background:" + powerBg + ";color:#FFFFFF;font-family:inherit;font-size:15.5px;font-weight:700;cursor:pointer;display:flex;align-items:center;justify-content:center;gap:10px;box-shadow:0 10px 24px color-mix(in srgb," + powerBg + " 34%,transparent);transition:transform .12s,opacity .15s}"
                + ".power:hover:not(:disabled){opacity:0.93;transform:translateY(-1px)}"
                + ".power:disabled{opacity:0.68;cursor:default}"
                + ".seg{display:flex;gap:4px;padding:3px;border-radius:12px;background:" + card + ";border:1px solid " + border + "}"
                + ".seg button{flex:1;height:28px;border:none;border-radius:9px;background:transparent;color:" + muted + ";font-family:inherit;font-size:11.5px;font-weight:600;cursor:pointer}"
                + ".seg button.act{background:" + accent + ";color:#FFFFFF}"
                + ".lnk-row{display:flex;align-items:center;justify-content:space-between;font-size:11px;color:" + muted + "}"
                + ".lnk{border:none;background:transparent;color:" + accent + ";font-family:inherit;font-size:11.5px;font-weight:600;cursor:pointer;padding:2px 0}"
                + ".lnk:hover{text-decoration:underline}"
                + ".row{display:flex;gap:7px;align-items:center}"
                + ".in{flex:1;min-width:0;height:36px;border-radius:11px;border:1px solid " + border + ";background:" + card + ";color:" + fg + ";font-family:inherit;font-size:12px;padding:0 10px;outline:none;user-select:text}"
                + ".in:focus{border-color:" + accent + "}"
                + ".sv{height:36px;padding:0 12px;border:none;border-radius:11px;background:" + accent + ";color:#FFFFFF;font-family:inherit;font-size:12px;font-weight:600;cursor:pointer;flex:0 0 auto}"
                + ".msg{margin-top:auto;font-size:11px;line-height:1.3;color:" + msgCol + ";text-align:center;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}"
                + "</style></head><body>"
                + "<div class=\"hd\">"
                + "<div class=\"hd-l\"><div class=\"hd-ic\"><svg width=\"16\" height=\"16\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2.2\" stroke-linejoin=\"round\"><path d=\"M12 3l8 3.5v5.5c0 5-3.4 8.6-8 10-4.6-1.4-8-5-8-10V6.5L12 3z\"/></svg></div><span>Обход</span></div>"
                + "<span class=\"pill\"><span class=\"dot\"></span>" + HtmlEsc(statusText) + "</span>"
                + "</div>"
                + "<button type=\"button\" class=\"power\" " + (_busy ? "disabled " : "") + "onclick=\"post({action:'toggle'});\">"
                + "<svg width=\"19\" height=\"19\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2.5\" stroke-linecap=\"round\"><path d=\"M12 2v10\"/><path d=\"M6.4 6.4a8 8 0 1 0 11.2 0\"/></svg>"
                + "<span>" + HtmlEsc(powerText) + "</span></button>"
                + "<div class=\"seg\">"
                + "<button type=\"button\" class=\"" + (_smartBypass ? "act" : "") + "\" onclick=\"post({action:'mode',smart:true});\">YouTube и др.</button>"
                + "<button type=\"button\" class=\"" + (_smartBypass ? "" : "act") + "\" onclick=\"post({action:'mode',smart:false});\">Весь трафик</button>"
                + "</div>"
                + "<div class=\"lnk-row\">"
                + "<span>" + (_smartBypass ? "RU и банки идут напрямую" : "Не вводите пароли через автопрокси") + "</span>"
                + "<button type=\"button\" class=\"lnk\" onclick=\"post({action:'toggle_custom'});\">" + (_customOpen ? "Скрыть" : "Свой прокси") + "</button>"
                + "</div>"
                + customHtml
                + "<div class=\"msg\">" + HtmlEsc(hint) + "</div>"
                + "<script>"
                + "function post(o){if(window.chrome&&window.chrome.webview)window.chrome.webview.postMessage(JSON.stringify(o));}"
                + "function save(){var el=document.getElementById('px');post({action:'save',value:el?(el.value||'').trim():''});}"
                + "document.addEventListener('keydown',function(e){if(e.key==='Escape')post({action:'close'});});"
                + "</script></body></html>";
        }

        private void Render()
        {
            if (!_ready || _view == null || _view.IsDisposed) return;
            _view.CoreWebView2.NavigateToString(RenderHtml());
        }

        private void OnMessage(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return;
            try
            {
                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> msg = js.DeserializeObject(raw) as Dictionary<string, object>;
                if (msg == null) return;
                object oAct;
                string act = msg.TryGetValue("action", out oAct) ? Convert.ToString(oAct) : "";

                if (act == "close") { HideSmooth(); return; }
                if (act == "toggle_custom")
                {
                    _customOpen = !_customOpen;
                    Render();
                    return;
                }
                if (act == "mode")
                {
                    object oS;
                    _smartBypass = msg.TryGetValue("smart", out oS) && Convert.ToBoolean(oS);
                    ApplyLiveRoute();
                    Render();
                    return;
                }
                if (act == "save")
                {
                    object oVal;
                    string val = msg.TryGetValue("value", out oVal) ? (Convert.ToString(oVal) ?? "").Trim() : "";
                    if (val.Length == 0)
                    {
                        _servers.Clear();
                        ProxyStore.SelectedId = "";
                        _autoEnabled = false;
                        ProxyStore.Enabled = false;
                        ApplyLiveRoute();
                        _customOpen = false;
                        _statusErr = false;
                        _statusMsg = "Переключено на авто-подбор ProxyGenerator.";
                        Render();
                        return;
                    }
                    ProxyServer cur = FindManual();
                    if (val.IndexOf("•••", StringComparison.Ordinal) >= 0 && cur != null && string.Equals(val, FormatServerMasked(cur), StringComparison.OrdinalIgnoreCase))
                    {
                        _customOpen = false;
                        _statusErr = false;
                        _statusMsg = "Свой прокси сохранён.";
                        Render();
                        return;
                    }
                    ProxyServer ps = ProxyStore.ParseLine(val, "socks5");
                    if (ps == null)
                    {
                        _statusErr = true;
                        _statusMsg = "Формат: socks5://, https:// или http://ip:port";
                        Render();
                        return;
                    }
                    _servers.Clear();
                    _servers.Add(ps);
                    ProxyStore.SelectedId = ps.Id;
                    _autoEnabled = false;
                    _customOpen = false;
                    ApplyLiveRoute();
                    _statusErr = false;
                    _statusMsg = "Сохранён: " + ps.Host + ":" + ps.Port;
                    Render();
                    return;
                }
                if (act == "toggle")
                {
                    if (_busy) return;
                    if (_autoEnabled || ProxyStore.Enabled)
                    {
                        _autoEnabled = false;
                        _activeAuto = null;
                        ProxyStore.Enabled = false;
                        ApplyLiveRoute();
                        _statusErr = false;
                        _statusMsg = "Обход выключен.";
                        Render();
                        return;
                    }

                    // Если пользователь указал свой прокси — проверяем его, при недоступности автоматически переходим на ProxyGenerator
                    ProxyServer manual = FindManual();
                    if (manual != null)
                    {
                        _busy = true;
                        _statusErr = false;
                        _statusMsg = "Проверка прокси…";
                        Render();
                        List<ProxyServer> snap = new List<ProxyServer>();
                        snap.Add(manual);
                        Task.Factory.StartNew(delegate
                        {
                            string st;
                            ProxyServer best = ProxyStore.VerifyAndPickBest(snap, out st);
                            if (best != null)
                            {
                                if (IsDisposed) return;
                                BeginInvoke((Action)(delegate
                                {
                                    _busy = false;
                                    ProxyStore.SelectedId = best.Id;
                                    ProxyStore.Enabled = true;
                                    _autoEnabled = false;
                                    _statusErr = false;
                                    _statusMsg = best.Protocol.ToUpperInvariant() + " " + best.Host + ":" + best.Port + " · " + best.PingMs + " мс";
                                    ApplyLiveRoute();
                                    Render();
                                }));
                                return;
                            }
                            string err;
                            List<ProxyServer> working = ProxyGeneratorClient.FindWorkingFastest(out err);
                            if (IsDisposed) return;
                            BeginInvoke((Action)(delegate
                            {
                                _busy = false;
                                if (working.Count > 0)
                                {
                                    _autoPool = working;
                                    _activeAuto = working[0];
                                    _autoEnabled = true;
                                    if (_bridge != null) _bridge.ResetStats();
                                    _statusErr = false;
                                    _statusMsg = "Свой прокси недоступен — включён авто (" + working[0].PingMs + " мс)";
                                    ApplyLiveRoute();
                                }
                                else
                                {
                                    _autoEnabled = false;
                                    _activeAuto = null;
                                    ProxyStore.Enabled = false;
                                    _statusErr = true;
                                    _statusMsg = string.IsNullOrEmpty(err) ? "Серверы недоступны." : err;
                                }
                                Render();
                            }));
                        });
                        return;
                    }

                    // Авто-подбор в один клик из ProxyGenerator (MostStable ∩ YouTube)
                    _busy = true;
                    _statusErr = false;
                    _statusMsg = "Подбираю рабочий прокси (ProxyGenerator)…";
                    Render();
                    Task.Factory.StartNew(delegate
                    {
                        string err;
                        List<ProxyServer> working = ProxyGeneratorClient.FindWorkingFastest(out err);
                        if (IsDisposed) return;
                        BeginInvoke((Action)(delegate
                        {
                            _busy = false;
                            if (working.Count > 0)
                            {
                                _autoPool = working;
                                _activeAuto = working[0];
                                _autoEnabled = true;
                                if (_bridge != null) _bridge.ResetStats();
                                _statusErr = false;
                                _statusMsg = "";
                                ApplyLiveRoute();
                            }
                            else
                            {
                                _autoEnabled = false;
                                _activeAuto = null;
                                _statusErr = true;
                                _statusMsg = string.IsNullOrEmpty(err) ? "Не удалось найти рабочий прокси." : err;
                            }
                            Render();
                        }));
                    });
                    return;
                }
            }
            catch { }
        }
    }
}
