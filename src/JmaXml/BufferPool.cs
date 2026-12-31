namespace JmaXml;

internal abstract class BufferPool
{
    private const int MinBufferLength = 8;

    private readonly List<object?[]> _buffers = [];

    public object?[] RentBuffer(int minLength)
    {
        for (var i = _buffers.Count - 1; i >= 0; i--)
        {
            var buffer = _buffers[i];
            if (buffer.Length >= minLength)
            {
                _buffers.RemoveAt(i);
                return buffer;
            }
        }
        return new object?[Math.Max(MinBufferLength, minLength)];
    }

    public void ReturnBuffer(object?[] buffer) => _buffers.Add(buffer);
}
