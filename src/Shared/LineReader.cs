using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;

// Gemeinsam genutzt von DeskShades (Steuer-Pipe) und dem Touch-Portal-Plugin (Pipe zu DeskShades, Socket zu Touch Portal).
namespace DeskShades.Remote
{
    /// <summary>
    /// Liest UTF-8-Zeilen (getrennt durch „\n“) aus einem Stream. Eine Zeile über <c>maxLineBytes</c> wirft eine
    /// IOException – ein Gegenüber, das nie einen Zeilenumbruch schickt, belegt so nicht unbegrenzt Speicher.
    /// </summary>
    internal sealed class LineReader
    {
        private readonly Stream _stream;
        private readonly int _maxLineBytes;
        private readonly byte[] _buffer;
        private readonly List<byte> _pending = new();
        private int _position, _count;

        public LineReader(Stream stream, int maxLineBytes, int bufferSize = 8192)
        {
            _stream = stream;
            _maxLineBytes = maxLineBytes;
            _buffer = new byte[Math.Max(1, Math.Min(bufferSize, maxLineBytes + 1))];
        }

        /// <summary>Nächste Zeile ohne „\n“, oder null, wenn die Gegenseite die Verbindung geschlossen hat.</summary>
        public async Task<string?> ReadLineAsync(CancellationToken token)
        {
            while (true)
            {
                while (_position < _count)
                {
                    byte b = _buffer[_position++];
                    if (b == (byte)'\n')
                    {
                        var line = Encoding.UTF8.GetString(_pending.ToArray());
                        _pending.Clear();
                        return line;
                    }
                    _pending.Add(b);
                    if (_pending.Count > _maxLineBytes) throw new IOException("Zeile zu lang.");
                }

                _count = await _stream.ReadAsync(_buffer, token).ConfigureAwait(false);
                _position = 0;
                if (_count == 0) return null;
            }
        }
    }
}
