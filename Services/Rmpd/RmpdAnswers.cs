using System.Xml.Linq;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Sent;

namespace ProMapCargo.Api.Services.Rmpd;

public sealed record RmpdVerdict(RmpdDeclarationStatus Status, string Type, string Message, string? RmpdNumber, string? CarrierKey, string? RemoteStatus,
    XDocument? Confirmation = null);

/// <summary>
/// Reads RMPD's answers: RMPD_110 (registration confirmed) and RMPD_111 (view after an update or
/// cancellation) carry the RMPD number, carrier key and status; RMPD_500 is the generic answer,
/// with TypeOfNotification 0 for errors and 1 for a valid operation.
/// </summary>
public static class RmpdAnswers
{
    public static RmpdVerdict? Interpret(IEnumerable<PuescDocument> documents)
    {
        RmpdVerdict? verdict = null;
        foreach (var doc in documents)
        {
            var root = doc.Xml.Root!;
            switch (doc.MessageType)
            {
                case "RMPD_110" or "RMPD_111":
                    var number = Value(root, "RmpdNumber");
                    var status = Value(root, "RmpdStatus");
                    verdict = new RmpdVerdict(RmpdDeclarationStatus.Registered, doc.MessageType,
                        $"RMPD je potvrdio prijavu{(number is null ? "" : " " + number)}{(status is null ? "" : $" (status {status})")}.",
                        number, Value(root, "CarrierKey"), status, doc.Xml);
                    break;
                case "RMPD_500":
                    var messages = root.Descendants().Where(e => e.Name.LocalName == "ListOfMessages")
                        .Select(m => $"{Value(m, "CodeOfMessage")}: {Value(m, "Message")}")
                        .ToList();
                    var text = messages.Count == 0 ? "bez opisa." : string.Join("; ", messages);
                    if (Value(root, "TypeOfNotification") == "1")
                    {
                        // A valid operation (update, cancellation): keep a confirmation from the same batch if there is one.
                        verdict ??= new RmpdVerdict(RmpdDeclarationStatus.Registered, doc.MessageType, "RMPD je prihvatio: " + text,
                            Value(root, "RmpdNumber"), null, null);
                        break;
                    }

                    // A refusal wins over a confirmation in the same batch: it is the answer to the newer message.
                    return new RmpdVerdict(RmpdDeclarationStatus.Rejected, doc.MessageType, "RMPD je odbio prijavu: " + text,
                        Value(root, "RmpdNumber"), null, null);
            }
        }

        return verdict;
    }

    private static string? Value(XElement scope, string name)
        => scope.Descendants().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim() is { Length: > 0 } v ? v : null;
}
