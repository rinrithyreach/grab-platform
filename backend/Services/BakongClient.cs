using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Grab.Api.Middleware;
using Grab.Api.Models;

namespace Grab.Api.Services;

// Individual dynamic KHQR. The API token never goes to a browser or into the QR.
public sealed class BakongClient(HttpClient http, IConfiguration config, IHostEnvironment env)
{
    public bool Demo => env.IsDevelopment() && (config["Bakong:Mode"] ?? "Demo") == "Demo";
    private string Account => config["Bakong:Account"] ?? "";

    private static string Field(string tag, string value) => tag + value.Length.ToString("00", CultureInfo.InvariantCulture) + value;

    public string Generate(WalletTopUp topUp)
    {
        var name = config["Bakong:Name"] ?? "";
        var city = config["Bakong:City"] ?? "PHNOM PENH";
        if (config["Bakong:Mode"] != "Live" || string.IsNullOrWhiteSpace(config["Bakong:Token"])
            || Account.Length > 32 || !Regex.IsMatch(Account, @"^[A-Za-z0-9._-]+@[A-Za-z0-9]+$")
            || !Regex.IsMatch(name, "^[ -~]{1,25}$") || !Regex.IsMatch(city, "^[ -~]{1,15}$"))
            throw new ApiException(503, "Bakong is not configured for payments.");
        var code = topUp.Currency == PaymentCurrency.USD ? "840" : "116";
        var amount = topUp.PaidAmount.ToString(topUp.PaidAmount % 1 == 0 ? "0" : "0.00", CultureInfo.InvariantCulture);
        var raw = "000201010212" + Field("29", Field("00", Account)) + "520459995303" + code
            + Field("54", amount) + "5802KH" + Field("59", name) + Field("60", city)
            + Field("62", Field("01", topUp.Id.ToString("N")[..20]))
            + Field("99", Field("00", topUp.CreatedAt.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture))
                + Field("01", topUp.ExpiresAt.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture))) + "6304";
        var crc = 0xFFFF;
        foreach (byte b in Encoding.ASCII.GetBytes(raw))
        {
            crc ^= b << 8;
            for (var i = 0; i < 8; i++)
                crc = ((crc << 1) ^ ((crc & 0x8000) != 0 ? 0x1021 : 0)) & 0xFFFF;
        }
        return raw + crc.ToString("X4", CultureInfo.InvariantCulture);
    }

    private record Transaction(string? Hash, string? ToAccountId, decimal Amount, string? Currency);
    private record Result(int? ResponseCode, int? ErrorCode, Transaction? Data);

    public async Task<string?> Verify(WalletTopUp topUp, CancellationToken ct)
    {
        if (config["Bakong:Mode"] != "Live" || string.IsNullOrWhiteSpace(config["Bakong:Token"]) ||
            string.IsNullOrWhiteSpace(Account))
            throw new ApiException(503, "Bakong is not configured for payment verification.");
        // Bakong's lookup identifier is the MD5 of the exact issued payload.
        var md5 = Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(topUp.Qr)));
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api-bakong.nbc.gov.kh/v1/check_transaction_by_md5");
        request.Headers.Authorization = new("Bearer", config["Bakong:Token"]);
        request.Content = JsonContent.Create(new { md5 });
        try
        {
            using var response = await http.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            var result = await response.Content.ReadFromJsonAsync<Result>(ct);
            if (result is { ResponseCode: 1, ErrorCode: 1 }) return null;
            if (result is not { ResponseCode: 0, Data: { } tx } || string.IsNullOrWhiteSpace(tx.Hash)
                || tx.Hash.Length > 128 || tx.ToAccountId != Account || tx.Amount != topUp.PaidAmount
                || tx.Currency != topUp.Currency.ToString())
                throw new ApiException(502, "Payment could not be verified. Check the wallet again or contact support.");
            return tx.Hash;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || ex is TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new ApiException(503, "Bakong is unavailable. Check this payment again later.");
        }
    }
}
