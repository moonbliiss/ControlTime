using System.Globalization;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit { }
}

namespace ControlTime
{
    // Keep the usage file compatible with the DateOnly format of the .NET 10 build.
    [JsonConverter(typeof(DateConverter))]
    public readonly record struct DateOnly(DateTime Value)
    {
        public static DateOnly FromDateTime(DateTime value) => new(value.Date);
        public static bool operator >(DateOnly left, DateOnly right) => left.Value > right.Value;
        public static bool operator <(DateOnly left, DateOnly right) => left.Value < right.Value;
    }

    internal sealed class DateConverter : JsonConverter<DateOnly>
    {
        private const string Format = "yyyy-MM-dd";

        public override DateOnly Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            new(DateTime.ParseExact(reader.GetString()!, Format, CultureInfo.InvariantCulture));

        public override void Write(Utf8JsonWriter writer, DateOnly value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.Value.ToString(Format, CultureInfo.InvariantCulture));
    }

    internal static class FrameworkPipeExtensions
    {
        public static async Task ReadExactlyAsync(this PipeStream pipe, byte[] buffer, CancellationToken token)
        {
            int offset = 0;
            while (offset < buffer.Length)
            {
                int count = await pipe.ReadAsync(buffer, offset, buffer.Length - offset, token).ConfigureAwait(false);
                if (count == 0)
                    throw new EndOfStreamException();
                offset += count;
            }
        }
    }

    internal static class CryptographicOperations
    {
        public static void ZeroMemory(byte[] bytes) => Array.Clear(bytes, 0, bytes.Length);

        public static bool FixedTimeEquals(byte[] left, byte[] right)
        {
            if (left.Length != right.Length)
                return false;
            int difference = 0;
            for (int i = 0; i < left.Length; i++)
                difference |= left[i] ^ right[i];
            return difference == 0;
        }
    }
}
