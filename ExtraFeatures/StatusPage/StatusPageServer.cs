using Serilog;
using System;
using System.Collections.Specialized;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web;

namespace opentuner.ExtraFeatures.StatusPage
{
    // The info line of a tuner as a web page for OBS (#504): /status is a page with a transparent background which loads
    // /status.png again and again; the picture is drawn by the info line itself. On 127.0.0.1 only, read only.
    public sealed class StatusPageServer
    {
        private const int MaxHeaderBytes = 8192;
        private const int RefreshMs = 500;

        private readonly Func<NameValueCollection, byte[]> _picture;
        private TcpListener _listener;
        private CancellationTokenSource _cancel;

        public int Port { get; private set; }

        // picture: the PNG for the parameters of the address (tuner, width, scale); called on a thread of the server
        public StatusPageServer(Func<NameValueCollection, byte[]> picture)
        {
            _picture = picture;
        }

        public bool Start(int port)
        {
            try
            {
                _listener = new TcpListener(IPAddress.Loopback, port);
                _listener.Start();
            }
            catch (SocketException ex)
            {
                Log.Warning("Status page: port " + port + " cannot be opened (" + ex.Message + ")");
                _listener = null;
                return false;
            }

            Port = port;
            _cancel = new CancellationTokenSource();
            _ = AcceptLoop(_listener, _cancel.Token);
            Log.Information("Status page on http://127.0.0.1:" + port + "/status");
            return true;
        }

        public void Stop()
        {
            var listener = _listener;
            _listener = null;
            if (listener == null)
                return;

            try { _cancel?.Cancel(); } catch (Exception) { }
            try { listener.Stop(); }
            catch (Exception ex) { Log.Warning(ex, "Status page stop failed"); }
        }

        private async Task AcceptLoop(TcpListener listener, CancellationToken cancel)
        {
            while (!cancel.IsCancellationRequested)
            {
                TcpClient tcp;
                try
                {
                    tcp = await listener.AcceptTcpClientAsync(cancel).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    return;   // stopped
                }

                _ = Task.Run(() => Answer(tcp, cancel));
            }
        }

        // one request per connection
        private async Task Answer(TcpClient tcp, CancellationToken cancel)
        {
            try
            {
                using (tcp)
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel))
                {
                    timeout.CancelAfter(5000);
                    var stream = tcp.GetStream();

                    var buffer = new byte[MaxHeaderBytes];
                    int length = 0;
                    string request = null;
                    while (request == null && length < buffer.Length)
                    {
                        int read = await stream.ReadAsync(buffer, length, buffer.Length - length, timeout.Token).ConfigureAwait(false);
                        if (read == 0)
                            return;
                        length += read;
                        string text = Encoding.ASCII.GetString(buffer, 0, length);
                        if (text.Contains("\r\n\r\n"))
                            request = text;
                    }
                    if (request == null)
                        return;

                    string[] lines = request.Split(new[] { "\r\n" }, StringSplitOptions.None);
                    string[] first = lines[0].Split(' ');
                    if (first.Length < 3 || first[0] != "GET" || !HostIsLocal(lines))
                    {
                        await Send(stream, "400 Bad Request", "text/plain", Array.Empty<byte>(), timeout.Token).ConfigureAwait(false);
                        return;
                    }

                    string target = first[1];
                    int question = target.IndexOf('?');
                    string path = question < 0 ? target : target.Substring(0, question);
                    var query = HttpUtility.ParseQueryString(question < 0 ? "" : target.Substring(question + 1));

                    if (path == "/status" || path == "/")
                        await Send(stream, "200 OK", "text/html; charset=utf-8", Encoding.UTF8.GetBytes(Page), timeout.Token).ConfigureAwait(false);
                    else if (path == "/status.png")
                        await Send(stream, "200 OK", "image/png", _picture(query), timeout.Token).ConfigureAwait(false);
                    else
                        await Send(stream, "404 Not Found", "text/plain", Array.Empty<byte>(), timeout.Token).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is OperationCanceledException || ex is ObjectDisposedException)
            {
                // the browser went away, or the server stops
            }
            catch (Exception ex)
            {
                Log.Warning("Status page: " + ex.Message);
            }
        }

        // only requests addressed to this PC: a web page from elsewhere cannot read the line through a name of its own
        private static bool HostIsLocal(string[] lines)
        {
            foreach (string line in lines)
            {
                if (!line.StartsWith("Host:", StringComparison.OrdinalIgnoreCase))
                    continue;
                string host = line.Substring(5).Trim();
                int colon = host.LastIndexOf(':');
                if (colon > 0)
                    host = host.Substring(0, colon);
                return host == "127.0.0.1" || host.Equals("localhost", StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }

        private static async Task Send(Stream stream, string status, string type, byte[] body, CancellationToken cancel)
        {
            byte[] head = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Type: " + type + "\r\nContent-Length: " + body.Length +
                                                  "\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(head, 0, head.Length, cancel).ConfigureAwait(false);
            await stream.WriteAsync(body, 0, body.Length, cancel).ConfigureAwait(false);
        }

        // the next picture is asked for when the last one has arrived; without OpenReceiver the page shows nothing
        private static readonly string Page =
            "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>OpenReceiver status line</title>" +
            "<style>html,body{margin:0;padding:0;background:transparent;overflow:hidden}img{display:block}</style></head>" +
            "<body><img id=\"line\" alt=\"\"><script>" +
            "const line=document.getElementById('line');" +
            "function next(){const image=new Image();" +
            "image.onload=()=>{line.src=image.src;line.style.visibility='visible';setTimeout(next," + RefreshMs + ");};" +
            "image.onerror=()=>{line.style.visibility='hidden';setTimeout(next,2000);};" +
            "const q=location.search;image.src='status.png'+q+(q?'&':'?')+'t='+Date.now();}" +
            "next();</script></body></html>";
    }
}
