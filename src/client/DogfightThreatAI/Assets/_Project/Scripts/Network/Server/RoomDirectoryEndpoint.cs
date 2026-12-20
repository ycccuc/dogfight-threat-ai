using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

// Read-only HTTP endpoint for the gateway. Unity state is published by the main thread.
internal sealed class RoomDirectoryEndpoint : IDisposable
{
    private readonly TcpListener listener;
    private volatile bool stopping;
    private volatile byte[] snapshot;

    public RoomDirectoryEndpoint(int port, string initialSnapshot)
    {
        Publish(initialSnapshot);
        listener = new TcpListener(IPAddress.Any, port);
        listener.Start(8);
        _ = Task.Run(Serve);
    }

    public void Publish(string json)
    {
        snapshot = Encoding.UTF8.GetBytes(json);
    }

    private void Serve()
    {
        while (!stopping)
        {
            try
            {
                using (TcpClient client = listener.AcceptTcpClient())
                {
                    client.ReceiveTimeout = 1000;
                    client.SendTimeout = 1000;
                    Respond(client.GetStream());
                }
            }
            catch (SocketException) when (stopping)
            {
                return;
            }
            catch (IOException)
            {
                // A timed-out or disconnected requester must not stop the directory.
            }
            catch (SocketException)
            {
                // Continue accepting after a transient connection failure.
            }
            catch (InvalidOperationException) when (stopping)
            {
                return;
            }
        }
    }

    private void Respond(NetworkStream stream)
    {
        var buffer = new byte[4096];
        var timer = Stopwatch.StartNew();
        int length = 0;
        int lineEnd = -1;
        int headerEnd = -1;
        while (length < buffer.Length && timer.ElapsedMilliseconds < 1000)
        {
            int received = stream.Read(buffer, length, buffer.Length - length);
            if (received == 0)
            {
                return;
            }
            int start = System.Math.Max(0, length - 3);
            length += received;
            for (int i = start; i + 1 < length; i++)
            {
                if (buffer[i] != 13 || buffer[i + 1] != 10)
                {
                    continue;
                }
                if (lineEnd < 0)
                {
                    lineEnd = i;
                }
                if (i + 3 < length && buffer[i + 2] == 13 && buffer[i + 3] == 10)
                {
                    headerEnd = i + 4;
                    break;
                }
            }
            if (headerEnd >= 0)
            {
                break;
            }
        }
        if (headerEnd < 0 || lineEnd < 0)
        {
            return;
        }

        string[] request = Encoding.ASCII.GetString(buffer, 0, lineEnd).Split(' ');
        if (request.Length != 3)
        {
            WriteResponse(stream, "400 Bad Request", Array.Empty<byte>());
        }
        else if (request[1] != "/rooms")
        {
            WriteResponse(stream, "404 Not Found", Array.Empty<byte>());
        }
        else if (request[0] != "GET")
        {
            WriteResponse(stream, "405 Method Not Allowed", Array.Empty<byte>());
        }
        else
        {
            WriteResponse(stream, "200 OK", snapshot);
        }
    }

    private static void WriteResponse(NetworkStream stream, string status, byte[] body)
    {
        byte[] headers = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\n" +
            "Content-Type: application/json; charset=utf-8\r\nCache-Control: no-store\r\n" +
            $"Content-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        stream.Write(headers, 0, headers.Length);
        stream.Write(body, 0, body.Length);
    }

    public void Dispose()
    {
        stopping = true;
        listener.Stop();
    }
}
