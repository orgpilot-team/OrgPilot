using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.VisualBasic.FileIO;
using OrgPilot.Foundation.Archive;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal enum DocumentFormat { Markdown, Csv }

internal sealed record DocumentParsePolicy(IReadOnlySet<DocumentFormat> AllowedFormats, int MaximumBytes,
    int MaximumFragments, int MaximumFragmentCharacters, int MaximumCsvColumns);

internal sealed record DocumentFragment(int Ordinal, string Sha256, string Text);

internal sealed record DocumentParseResult(ArchiveReference Archive, DocumentFormat Format, string ParserVersion,
    string Status, IReadOnlyList<DocumentFragment> Fragments);

// The caller establishes authorization and supplies the approved limits. The parse result is derived only
// from verified archived bytes. Its fragments remain untrusted text until the downstream use case validates it.
internal sealed class ArchivedDocumentParser(IProtectedFileArchive archive)
{
    private const string Version = "1.0";
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal async Task<DocumentParseResult> ParseAsync(ArchiveReference reference, DocumentFormat format,
        DocumentParsePolicy policy, CancellationToken token)
    {
        if (policy.MaximumBytes <= 0 || policy.MaximumFragments <= 0 || policy.MaximumFragmentCharacters <= 0 ||
            policy.MaximumCsvColumns <= 0)
        {
            throw new ArgumentException("Document parsing requires positive, approved resource bounds.", nameof(policy));
        }

        if ((format is not (DocumentFormat.Markdown or DocumentFormat.Csv)) || !policy.AllowedFormats.Contains(format))
        {
            return Failed("unsupported_format");
        }

        if (reference.Size <= 0 || reference.Size > policy.MaximumBytes)
        {
            return Failed(reference.Size == 0 ? "empty_document" : "invalid_size");
        }

        try
        {
            await using var content = await archive.OpenVerifiedAsync(reference, token);
            using var reader = new StreamReader(content, Utf8, detectEncodingFromByteOrderMarks: false);
            var text = await reader.ReadToEndAsync(token);
            if (text.StartsWith('\uFEFF'))
            {
                text = text[1..];
            }

            if (text.Contains('\0'))
            {
                return Failed("invalid_encoding");
            }

            var fragments = new List<DocumentFragment>();
            IEnumerable<string> parts = format == DocumentFormat.Markdown ? Paragraphs(text) : CsvRows(text, policy);
            foreach (var part in parts)
            {
                token.ThrowIfCancellationRequested();
                if (fragments.Count >= policy.MaximumFragments || part.Length > policy.MaximumFragmentCharacters)
                {
                    return Failed("fragment_limit");
                }

                fragments.Add(new(fragments.Count + 1, Convert.ToHexStringLower(SHA256.HashData(Utf8.GetBytes(part))), part));
            }

            return fragments.Count == 0 ? Failed("empty_document") : new(reference, format, Version, "parsed", fragments);
        }
        catch (DecoderFallbackException)
        {
            return Failed("invalid_encoding");
        }
        catch (MalformedLineException)
        {
            return Failed("invalid_csv");
        }
        catch (DocumentFormatException)
        {
            return Failed("invalid_csv");
        }
        catch (InvalidDataException)
        {
            return Failed("archive_integrity_failure");
        }
        catch (FileNotFoundException)
        {
            return Failed("archive_unavailable");
        }

        DocumentParseResult Failed(string status) => new(reference, format, Version, status, []);
    }

    private static IEnumerable<string> Paragraphs(string text)
    {
        using var reader = new StringReader(text);
        var paragraph = new StringBuilder();
        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                if (paragraph.Length > 0)
                {
                    yield return paragraph.ToString();
                    paragraph.Clear();
                }

                continue;
            }

            if (paragraph.Length > 0)
            {
                paragraph.Append('\n');
            }

            paragraph.Append(line);
        }

        if (paragraph.Length > 0)
        {
            yield return paragraph.ToString();
        }
    }

    private static IEnumerable<string> CsvRows(string text, DocumentParsePolicy policy)
    {
        using var parser = new TextFieldParser(new StringReader(text))
        {
            TextFieldType = FieldType.Delimited,
            HasFieldsEnclosedInQuotes = true,
            TrimWhiteSpace = false
        };
        parser.SetDelimiters(",");
        var header = parser.ReadFields();
        if (header is null)
        {
            yield break;
        }

        if (header.Length > policy.MaximumCsvColumns || header.Any(string.IsNullOrWhiteSpace) ||
            header.Distinct(StringComparer.Ordinal).Count() != header.Length)
        {
            throw new DocumentFormatException();
        }

        while (parser.ReadFields() is { } fields)
        {
            if (fields.Length != header.Length)
            {
                throw new DocumentFormatException();
            }

            yield return JsonSerializer.Serialize(header.Zip(fields).ToDictionary(pair => pair.First,
                pair => pair.Second, StringComparer.Ordinal));
        }
    }

    private sealed class DocumentFormatException : Exception;
}
