using System.Xml.Linq;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Sent;

public sealed record SentVerdict(SentDeclarationStatus Status, string Type, string Message);

/// <summary>Reads SENT's answers: SENT_211 / SENT_111 confirm the supplement, SENT_500 refuses it.</summary>
public static class SentAnswers
{
    /// <summary>The verdict of the answers, or null while none of them is one SENT gives to a supplement.</summary>
    public static SentVerdict? Interpret(IEnumerable<PuescDocument> documents)
    {
        SentVerdict? verdict = null;
        foreach (var doc in documents)
        {
            var root = doc.Xml.Root!;
            switch (doc.MessageType)
            {
                case "SENT_211" or "SENT_111":
                    var status = Value(root, "SentStatus");
                    verdict = new SentVerdict(SentDeclarationStatus.Confirmed, doc.MessageType,
                        status is null ? "SENT je potvrdio dopunu." : $"SENT je potvrdio dopunu (status {status}).");
                    break;
                case "SENT_500":
                    var messages = root.Descendants().Where(e => e.Name.LocalName == "ListOfMessages")
                        .Select(m => $"{Value(m, "CodeOfMessage")}: {Value(m, "Message")}")
                        .ToList();
                    // A refusal wins over a confirmation in the same batch: it is the newer answer to a correction.
                    return new SentVerdict(SentDeclarationStatus.Rejected, doc.MessageType,
                        "SENT je odbio dopunu: " + (messages.Count == 0 ? "bez opisa." : string.Join("; ", messages)));
            }
        }

        return verdict;
    }

    private static string? Value(XElement scope, string name)
        => scope.Descendants().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim();
}
