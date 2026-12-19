namespace GCopilotUI.Core.Services;

// Menyaring peringatan sistem Copilot CLI yang tiba sebagai chunk teks agent di awal balasan,
// contohnya "Warning: Connected Connectors could not be loaded; ..." saat login memakai PAT
// (connector MCP remote milik akun GitHub hanya bisa dimuat dengan sesi OAuth pengguna).
// Peringatan seperti itu bukan isi balasan model: buang dari teks pesan, lalu pemanggil
// mencatatnya ke log dan menampilkannya sebagai toast sekali per sesi.
public static class CliWarningFilter
{
    public const string ConnectorWarningMarker = "Warning: Connected Connectors could not be loaded";
    public const string ConnectorWarningSentenceEnd = "remain available.";

    // Batas buffer chunk awal; melewati ini teks diteruskan apa adanya agar tidak menahan balasan
    private const int MaxBufferedLength = 400;

    // Memproses chunk awal balasan assistant. Selama belum "decided", chunk ditahan di buffer
    // sampai jelas apakah teks awal adalah peringatan connector CLI (termasuk bila peringatan
    // terpotong di tengah antar-chunk). Mengembalikan teks yang aman ditambahkan ke pesan.
    public static string FilterInitialChunk(
        ref string buffer,
        ref bool decided,
        string? delta,
        out bool warningStripped)
    {
        warningStripped = false;
        if (decided)
        {
            return delta ?? string.Empty;
        }

        var combined = buffer + (delta ?? string.Empty);
        var trimmed = combined.TrimStart();

        if (trimmed.StartsWith(ConnectorWarningMarker, StringComparison.Ordinal))
        {
            var endIndex = combined.IndexOf(ConnectorWarningSentenceEnd, StringComparison.Ordinal);
            if (endIndex < 0)
            {
                if (combined.Length > MaxBufferedLength)
                {
                    decided = true;
                    buffer = string.Empty;
                    return combined;
                }

                // Kalimat peringatan belum utuh; tunggu chunk berikutnya
                buffer = combined;
                return string.Empty;
            }

            warningStripped = true;
            decided = true;
            buffer = string.Empty;
            var remainder = combined[(endIndex + ConnectorWarningSentenceEnd.Length)..];
            return remainder.TrimStart('\r', '\n', ' ', '\t');
        }

        if (ConnectorWarningMarker.StartsWith(trimmed, StringComparison.Ordinal))
        {
            // Teks awal masih mungkin menjadi peringatan connector (prefix penanda)
            buffer = combined;
            return string.Empty;
        }

        decided = true;
        buffer = string.Empty;
        return combined;
    }
}
