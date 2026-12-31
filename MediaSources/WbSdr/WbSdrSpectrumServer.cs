// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 DH1RK
// Additional attribution term under section 7(b) of the GNU GPL v3: see ADDITIONAL-TERMS.md in this folder.

using Serilog;
using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace opentuner.MediaSources.WbSdr
{
    // The spectrum of the receiver for other programs on this PC (#543), for example OpenTransmitter when the BATC server is down.
    // Same protocol as the BATC server: WebSocket ".../wb/fft", sub-protocol "fft_m0dtslivetune", one binary message per picture with
    // 922 values of 16 bit over 10490.5 - 10499.5 MHz. One difference: a value of 0 means "the receiver does not see this part".
    // Loopback only. A plain TcpListener with the handshake done here, HttpListener would need a URL reservation (administrator).
    // The pictures are only calculated while a program is connected.
    sealed class WbSdrSpectrumServer
    {
        private const string Path = "/wb/fft";
        private const string Protocol = "fft_m0dtslivetune";
        private const string HandshakeGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";    // RFC 6455
        private const int MaxHeaderBytes = 8192;

        private class Client
        {
            public WebSocket Socket;
            public readonly SemaphoreSlim SendLock = new SemaphoreSlim(1, 1);
        }

        private readonly WbSdrSpectrumFeed _feed;
        private readonly ConcurrentDictionary<Guid, Client> _clients = new ConcurrentDictionary<Guid, Client>();
        private readonly object _feed_lock = new object();
        private TcpListener _listener;
        private CancellationTokenSource _cancel;

        public WbSdrSpectrumServer(WbSdrSpectrumFeed feed)
        {
            _feed = feed;
            _feed.callback += Publish;
        }

        public void Start(int port)
        {
            try
            {
                var listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start();
                _listener = listener;
                _cancel = new CancellationTokenSource();
                var cancel = _cancel.Token;
                Task.Run(() => AcceptLoop(listener, cancel));
                Log.Information("Spectrum server: listening on ws://127.0.0.1:" + port + Path);
            }
            catch (Exception ex)
            {
                // e.g. a second instance or another program has the port: the receiver runs without the server
                Log.Warning("Spectrum server: port " + port + " cannot be used (" + ex.Message + ")");
            }
        }

        // the window of the capture was moved
        public void SetCenter(double center_if_mhz)
        {
            _feed.SetCenter(center_if_mhz);
        }

        public void Stop()
        {
            _cancel?.Cancel();
            _listener?.Stop();
            _listener = null;
            foreach (Client client in _clients.Values)
                client.Socket.Abort();
            lock (_feed_lock)
            {
                _clients.Clear();
                _feed.Shutdown();
            }
        }

        private void Publish(ushort[] frame)
        {
            var message = new byte[frame.Length * 2];
            Buffer.BlockCopy(frame, 0, message, 0, message.Length);    // little endian, as the BATC server sends it
            foreach (Client client in _clients.Values)
                _ = Send(client, message);
        }

        // a client which has not taken the last picture yet misses this one
        private static async Task Send(Client client, byte[] message)
        {
            if (!client.SendLock.Wait(0))
                return;
            try
            {
                if (client.Socket.State == WebSocketState.Open)
                    await client.Socket.SendAsync(new ArraySegment<byte>(message), WebSocketMessageType.Binary, true, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception)
            {
                client.Socket.Abort();      // the receive loop of the client ends and removes it
            }
            finally
            {
                client.SendLock.Release();
            }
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

                _ = Task.Run(() => HandleClient(tcp, cancel));
            }
        }

        private async Task HandleClient(TcpClient tcp, CancellationToken cancel)
        {
            Guid id = Guid.NewGuid();
            try
            {
                using (tcp)
                {
                    tcp.NoDelay = true;
                    WebSocket socket = await Handshake(tcp.GetStream(), cancel).ConfigureAwait(false);
                    if (socket == null)
                        return;

                    using (socket)
                    {
                        lock (_feed_lock)
                        {
                            if (cancel.IsCancellationRequested)
                                return;
                            _clients[id] = new Client { Socket = socket };
                            _feed.start();      // does nothing while it runs
                        }
                        Log.Information("Spectrum server: client connected");

                        // the client has nothing to say: read until it closes
                        var buffer = new byte[256];
                        while (socket.State == WebSocketState.Open)
                        {
                            var result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancel).ConfigureAwait(false);
                            if (result.MessageType == WebSocketMessageType.Close)
                            {
                                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, cancel).ConfigureAwait(false);
                                break;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Debug("Spectrum server: connection ended (" + ex.Message + ")");
            }
            finally
            {
                lock (_feed_lock)
                {
                    if (_clients.TryRemove(id, out _))
                    {
                        Log.Information("Spectrum server: client disconnected");
                        if (_clients.IsEmpty)
                            _feed.Shutdown();
                    }
                }
            }
        }

        // reads the HTTP request, answers it with "101 Switching Protocols" and returns the WebSocket (null: not a request for the spectrum)
        private static async Task<WebSocket> Handshake(NetworkStream stream, CancellationToken cancel)
        {
            var buffer = new byte[MaxHeaderBytes];
            int length = 0;
            string request = null;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                timeout.CancelAfter(5000);
                while (request == null)
                {
                    int read = await stream.ReadAsync(buffer, length, buffer.Length - length, timeout.Token).ConfigureAwait(false);
                    if (read == 0)
                        return null;
                    length += read;

                    string text = Encoding.ASCII.GetString(buffer, 0, length);
                    int end = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                    if (end >= 0)
                        request = text.Substring(0, end);
                    else if (length >= buffer.Length)
                        return null;
                }
            }

            string[] lines = request.Split(new[] { "\r\n" }, StringSplitOptions.None);
            string[] request_line = lines[0].Split(' ');
            string key = null, protocols = "", origin = null;
            for (int i = 1; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon <= 0)
                    continue;
                string name = lines[i].Substring(0, colon).Trim();
                string value = lines[i].Substring(colon + 1).Trim();
                if (name.Equals("Sec-WebSocket-Key", StringComparison.OrdinalIgnoreCase)) key = value;
                else if (name.Equals("Sec-WebSocket-Protocol", StringComparison.OrdinalIgnoreCase)) protocols = value;
                else if (name.Equals("Origin", StringComparison.OrdinalIgnoreCase)) origin = value;
            }

            bool spectrum = request_line.Length == 3 && request_line[0] == "GET" && request_line[1] == Path && !string.IsNullOrEmpty(key);
            if (!spectrum)
            {
                byte[] refusal = Encoding.ASCII.GetBytes("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(refusal, 0, refusal.Length, cancel).ConfigureAwait(false);
                return null;
            }

            // a client which asks for the sub-protocol insists on getting it back
            bool with_protocol = Array.Exists(protocols.Split(','), p => p.Trim() == Protocol);
            string accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + HandshakeGuid)));
            byte[] response = Encoding.ASCII.GetBytes(
                "HTTP/1.1 101 Switching Protocols\r\n" +
                "Upgrade: websocket\r\n" +
                "Connection: Upgrade\r\n" +
                "Sec-WebSocket-Accept: " + accept + "\r\n" +
                (with_protocol ? "Sec-WebSocket-Protocol: " + Protocol + "\r\n" : "") +
                "\r\n");
            await stream.WriteAsync(response, 0, response.Length, cancel).ConfigureAwait(false);

            return WebSocket.CreateFromStream(stream, new WebSocketCreationOptions { IsServer = true, SubProtocol = with_protocol ? Protocol : null, KeepAliveInterval = TimeSpan.Zero });
        }
    }
}
