using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Grab.Api.Data;
using Grab.Api.DTOs;
using Grab.Api.Models;
using Grab.Api.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Grab.Api.Tests;

/// <summary>Stands in for Claude: runs the real tools the way a model would, without any network call.</summary>
internal sealed class ScriptedModel : IAssistantModel
{
    public Func<string, IReadOnlyList<AssistantTurn>, IReadOnlyList<AssistantTool>, CancellationToken, Task<AssistantModelReply>> Script { get; set; }
        = (_, _, _, _) => Task.FromResult(new AssistantModelReply("", false));
    public int Calls { get; private set; }
    public string Name => "scripted";
    public Task<AssistantModelReply> Reply(string system, IReadOnlyList<AssistantTurn> turns, IReadOnlyList<AssistantTool> tools, CancellationToken ct)
    {
        Calls++;
        return Script(system, turns, tools, ct);
    }
}

public partial class ApiTests
{
    private static async Task<JsonElement> Call(IReadOnlyList<AssistantTool> tools, string name, object input) =>
        JsonDocument.Parse(await tools.Single(t => t.Name == name).Run(
            JsonSerializer.SerializeToElement(input).EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone()), default)).RootElement;

    [Fact]
    public async Task Assistant_finds_real_products_with_its_tools_and_the_app_falls_back_when_it_is_unavailable()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using (var scope = f.Services.CreateScope())
            await SampleCatalog.Seed(scope.ServiceProvider.GetRequiredService<GrabDbContext>(),
                scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>(), null, SampleCatalogSeeder.ImageDirectory, default);
        // Open around the clock, so "open now" does not depend on when the test runs.
        await WithDb(f, db => db.Merchants.ExecuteUpdateAsync(m => m.SetProperty(x => x.OpeningHours, "")));

        // Off (as in every other test): the app is told to answer on the device.
        using (var off = f.CreateClient())
        {
            Assert.False((await Read<AssistantStatusDto>(await off.GetAsync("/api/assistant"))).Available);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await off.PostAsJsonAsync("/api/assistant/chat",
                new AssistantChatRequest([new("user", "noodles")]))).StatusCode);
        }

        var model = new ScriptedModel();
        await using var host = f.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.AddSingleton<IAssistantModel>(model);
            s.PostConfigure<AssistantSettings>(o => o.Enabled = true);
        }));
        using var client = host.CreateClient();
        Assert.Equal(new AssistantStatusDto(true, "scripted"), await Read<AssistantStatusDto>(await client.GetAsync("/api/assistant")));

        string? system = null;
        IReadOnlyList<AssistantTurn>? seen = null;
        JsonElement soup = default, drinks = default, express = default, nothing = default, shown = default;
        model.Script = async (prompt, turns, tools, _) =>
        {
            (system, seen) = (prompt, turns);
            soup = await Call(tools, "search_products", new { query = "beef noodles soup", max_price = 4 });
            drinks = await Call(tools, "search_products", new { query = "tea", service = "GrabFood" });
            express = await Call(tools, "search_products", new { query = "tea", service = "GrabExpress" });
            nothing = await Call(tools, "search_products", new { query = "x" });
            var first = soup.GetProperty("results")[0].GetProperty("id").GetString();
            var tea = drinks.GetProperty("results")[0].GetProperty("id").GetString();
            shown = await Call(tools, "show_products", new { listing_ids = new[] { first, "not-an-id", Guid.NewGuid().ToString(), tea, first } });
            return new("ស៊ុបគុយទាវសាច់គោ $3.50 នៅ Golden Noodle House។", false);
        };
        var ask = new AssistantChatRequest([new("user", "Something warm"), new("assistant", "What do you feel like?"), new("user", "គុយទាវ និងតែ")], "km");
        var answer = await Read<AssistantChatResponse>(await client.PostAsJsonAsync("/api/assistant/chat", ask));
        Assert.Contains("reply in Khmer", system);
        Assert.Equal(ask.Messages.Select(m => (m.Role, m.Text)), seen!.Select(t => (t.Role, t.Text)));

        // Every search word counts, the most matching product comes first, and the price limit applies to any size.
        var top = soup.GetProperty("results")[0];
        Assert.Equal(("Beef Noodle Soup", "Golden Noodle House", true), (top.GetProperty("title").GetString(), top.GetProperty("store").GetString(), top.GetProperty("store_open_now").GetBoolean()));
        Assert.Equal(["Large", "Regular"], top.GetProperty("sizes").EnumerateArray().Select(x => x.GetProperty("name").GetString()).Order());
        Assert.Contains(top.GetProperty("add_ons").EnumerateArray(), a => a.GetProperty("choose_one_of").GetString() == "Spice level");
        Assert.All(soup.GetProperty("results").EnumerateArray(), r => Assert.True(r.GetProperty("price").GetDecimal() <= 4));
        Assert.Equal("Iced Lemon Tea", drinks.GetProperty("results")[0].GetProperty("title").GetString());
        Assert.Empty(express.GetProperty("results").EnumerateArray());
        Assert.True(nothing.TryGetProperty("error", out _));
        Assert.Equal(2, shown.GetProperty("shown").GetInt32());
        Assert.True(shown.TryGetProperty("note", out _));

        // The cards are current store data, in the model's order, and unknown ids are dropped.
        Assert.Equal("ស៊ុបគុយទាវសាច់គោ $3.50 នៅ Golden Noodle House។", answer.Message);
        Assert.Equal(["Beef Noodle Soup", "Iced Lemon Tea"], answer.Products.Select(p => p.Title));
        Assert.Equal("Golden Noodle House", answer.Products[0].Merchant.BusinessName);
        Assert.False(answer.Refused);

        // The conversation must alternate and end with the customer; long or empty messages are refused before any model call.
        var before = model.Calls;
        foreach (var bad in new AssistantChatRequest[]
        {
            new([new("user", "hi"), new("assistant", "Hello")]),
            new([new("assistant", "Hello"), new("user", "hi")]),
            new([new("user", new string('a', 501))]),
        })
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/assistant/chat", bad)).StatusCode);
        Assert.Equal(before, model.Calls);

        // A safety refusal is a normal answer without products.
        model.Script = (_, _, _, _) => Task.FromResult(new AssistantModelReply("", true));
        var refused = await Read<AssistantChatResponse>(await client.PostAsJsonAsync("/api/assistant/chat", new AssistantChatRequest([new("user", "something harmful")])));
        Assert.True(refused.Refused);
        Assert.Empty(refused.Products);

        // A failed call (no credentials, outage) pauses the assistant, and the app answers on the device meanwhile.
        model.Script = (_, _, _, _) => throw new HttpRequestException("offline");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsJsonAsync("/api/assistant/chat", new AssistantChatRequest([new("user", "rice")]))).StatusCode);
        Assert.False((await Read<AssistantStatusDto>(await client.GetAsync("/api/assistant"))).Available);
        var calls = model.Calls;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsJsonAsync("/api/assistant/chat", new AssistantChatRequest([new("user", "rice")]))).StatusCode);
        Assert.Equal(calls, model.Calls);

        // Each account has its own limit of eight messages a minute (each can be several paid model calls);
        // guests share a larger one per address, which is not used up by the account.
        using var member = host.CreateClient();
        SignIn(member, await Register(member, f.Password));
        for (var i = 0; i < 8; i++)
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await member.PostAsJsonAsync("/api/assistant/chat", new AssistantChatRequest([new("user", "rice")]))).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await member.PostAsJsonAsync("/api/assistant/chat", new AssistantChatRequest([new("user", "rice")]))).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsJsonAsync("/api/assistant/chat", new AssistantChatRequest([new("user", "rice")]))).StatusCode);
    }
}
