using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace ProMapCargo.Api.Services.Sent;

/// <summary>A document PUESC returned (an answer of SENT: SENT_211, SENT_111, SENT_500...).</summary>
public sealed record PuescDocument(string MessageType, XDocument Xml);

/// <summary>PUESC refused the call: B00x business errors, E00x technical ones, or HTTP/network.</summary>
public sealed class PuescException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>
/// The native PUESC web-service channel (seap_wsChannel, WS_PULL.wsdl in docs/sent): SOAP 1.1 with
/// WS-Addressing and a WS-Security UsernameToken (PasswordDigest). AcceptDocument hands over a SENT
/// message and returns its sysRef; GetDocuments with korelacjaSysref fetches SENT's answers to it.
/// The DIRECT channel answers only by e-mail, so it is not used.
/// </summary>
public sealed class PuescClient(HttpClient http)
{
    public const string ProductionUrl = "https://ws.puesc.gov.pl/seap_wsChannel/DocumentHandlingPort";
    public const string TestUrl = "https://te-ws.puesc.gov.pl/seap_wsChannel/DocumentHandlingPort";

    private static readonly XNamespace Soap = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly XNamespace Wsa = "http://www.w3.org/2005/08/addressing";
    private static readonly XNamespace Wsse = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";
    private static readonly XNamespace Wsu = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd";
    private static readonly XNamespace Ws = "http://www.mf.gov.pl/uslugiBiznesowe/WsPull/Usluga/2014/01_v2_0";
    private static readonly XNamespace Common = "http://www.mf.gov.pl/schematy/SISC/WsChannel/2014/01_v2_0";

    private const string DigestType = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-username-token-profile-1.0#PasswordDigest";
    private const string NonceEncoding = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-soap-message-security-1.0#Base64Binary";

    /// <summary>Sends a SENT message; returns the sysRef PUESC gave it.</summary>
    public async Task<string> AcceptDocumentAsync(bool test, string user, string password, string fileName, string xml, CancellationToken ct)
    {
        var body = new XElement(Ws + "AcceptDocumentRequest",
            new XElement(Common + "document",
                new XElement(Common + "content",
                    new XAttribute("filename", fileName),
                    new XAttribute("mime", "application/xml"),
                    Convert.ToBase64String(Encoding.UTF8.GetBytes(xml))),
                new XElement(Common + "targetSystems",
                    new XElement(Common + "system", "SENT"))));

        var response = await CallAsync(test, "AcceptDocument", user, password, body, ct);
        var sysRef = response.Descendants(Common + "sysRef").FirstOrDefault()?.Value
            ?? response.Descendants().FirstOrDefault(e => e.Name.LocalName == "sysRef")?.Value;
        return string.IsNullOrWhiteSpace(sysRef)
            ? throw new PuescException("E-NOREF", "PUESC je primio dokument, ali nije vratio broj (sysRef).")
            : sysRef.Trim();
    }

    /// <summary>SENT's answers to the document with this sysRef (empty while SENT is still working).</summary>
    public async Task<IReadOnlyList<PuescDocument>> GetAnswersAsync(bool test, string user, string password, string sysRef, CancellationToken ct)
    {
        var body = new XElement(Ws + "GetDocumentsRequest",
            new XElement(Ws + "korelacjaSysref", sysRef),
            new XElement(Ws + "targetSystem", "SENT"));

        var response = await CallAsync(test, "GetDocuments", user, password, body, ct);
        return ParseDocuments(response);
    }

    public static IReadOnlyList<PuescDocument> ParseDocuments(XDocument response)
    {
        var list = new List<PuescDocument>();
        foreach (var content in response.Descendants().Where(e => e.Name.LocalName == "content"))
        {
            try
            {
                var bytes = Convert.FromBase64String(content.Value.Trim());
                using var stream = new MemoryStream(bytes);
                var xml = XDocument.Load(stream);
                if (xml.Root is not null)
                {
                    list.Add(new PuescDocument(xml.Root.Name.LocalName, xml));
                }
            }
            catch (Exception e) when (e is FormatException or System.Xml.XmlException)
            {
                // Attachments (PDF) or broken content: not an answer we can read.
            }
        }

        return list;
    }

    /// <summary>WS-Security PasswordDigest: Base64(SHA-1(nonce + created + password)).</summary>
    public static string PasswordDigest(byte[] nonce, string created, string password)
    {
        var created8 = Encoding.UTF8.GetBytes(created);
        var password8 = Encoding.UTF8.GetBytes(password);
        var all = new byte[nonce.Length + created8.Length + password8.Length];
        nonce.CopyTo(all, 0);
        created8.CopyTo(all, nonce.Length);
        password8.CopyTo(all, nonce.Length + created8.Length);
        return Convert.ToBase64String(SHA1.HashData(all));
    }

    public static XDocument Envelope(string url, string action, string user, string password, XElement body, DateTimeOffset now, byte[] nonce)
    {
        var created = now.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        var expires = now.UtcDateTime.AddMinutes(5).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

        return new XDocument(
            new XElement(Soap + "Envelope",
                new XAttribute(XNamespace.Xmlns + "soapenv", Soap),
                new XAttribute(XNamespace.Xmlns + "wsa", Wsa),
                new XAttribute(XNamespace.Xmlns + "wsse", Wsse),
                new XAttribute(XNamespace.Xmlns + "wsu", Wsu),
                new XAttribute(XNamespace.Xmlns + "ws", Ws),
                new XAttribute(XNamespace.Xmlns + "com", Common),
                new XElement(Soap + "Header",
                    new XElement(Wsse + "Security",
                        new XAttribute(Soap + "mustUnderstand", "1"),
                        new XElement(Wsu + "Timestamp",
                            new XElement(Wsu + "Created", created),
                            new XElement(Wsu + "Expires", expires)),
                        new XElement(Wsse + "UsernameToken",
                            new XElement(Wsse + "Username", user),
                            new XElement(Wsse + "Password", new XAttribute("Type", DigestType), PasswordDigest(nonce, created, password)),
                            new XElement(Wsse + "Nonce", new XAttribute("EncodingType", NonceEncoding), Convert.ToBase64String(nonce)),
                            new XElement(Wsu + "Created", created))),
                    new XElement(Wsa + "Action", action),
                    new XElement(Wsa + "MessageID", "urn:uuid:" + Guid.NewGuid()),
                    new XElement(Wsa + "To", url)),
                new XElement(Soap + "Body", body)));
    }

    /// <summary>A SOAP fault as PuescException (businessErrorFault / techErrorFault carry errorCode + errorDesc).</summary>
    public static PuescException? Fault(XDocument response)
    {
        var fault = response.Descendants(Soap + "Fault").FirstOrDefault();
        if (fault is null)
        {
            return null;
        }

        string? Local(string name) => fault.Descendants().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim();
        var code = Local("errorCode") ?? Local("faultcode") ?? "FAULT";
        var text = Local("errorDesc") ?? Local("faultstring") ?? "PUESC je odbio poziv.";
        return new PuescException(code, text);
    }

    private async Task<XDocument> CallAsync(bool test, string action, string user, string password, XElement body, CancellationToken ct)
    {
        var url = test ? TestUrl : ProductionUrl;
        var envelope = Envelope(url, action, user, password, body, DateTimeOffset.UtcNow, RandomNumberGenerator.GetBytes(16));

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(envelope.ToString(SaveOptions.DisableFormatting), Encoding.UTF8, "text/xml"),
        };
        request.Headers.Add("SOAPAction", '"' + action + '"');
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/xml"));

        using var response = await http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);

        XDocument xml;
        try
        {
            xml = XDocument.Parse(text);
        }
        catch (System.Xml.XmlException)
        {
            throw new PuescException("HTTP" + (int)response.StatusCode, $"PUESC je odgovorio sa HTTP {(int)response.StatusCode} bez SOAP poruke.");
        }

        if (Fault(xml) is { } fault)
        {
            throw fault;
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new PuescException("HTTP" + (int)response.StatusCode, $"PUESC je odgovorio sa HTTP {(int)response.StatusCode}.");
        }

        return xml;
    }
}
