using System.Net;
using System.Net.Http.Json;
using Grab.Api.Controllers;
using Grab.Api.Data;
using Grab.Api.DTOs;
using Grab.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Grab.Api.Tests;

public partial class ApiTests
{
    private static async Task WithDb(ApiFactory f, Func<GrabDbContext, Task> work)
    {
        using var scope = f.Services.CreateScope();
        await work(scope.ServiceProvider.GetRequiredService<GrabDbContext>());
    }

    private static Task SetRide(ApiFactory f, Guid id, Action<Ride> change) => WithDb(f, async db =>
    {
        change(await db.Rides.SingleAsync(r => r.Id == id));
        await db.SaveChangesAsync();
    });

    private static async Task<RideDto> BookAndAccept(HttpClient customer, HttpClient driver)
    {
        var ride = await Read<RideDto>(await customer.PostAsJsonAsync("/api/rides", Booking()));
        Assert.Equal(HttpStatusCode.OK, (await driver.PatchAsJsonAsync($"/api/rides/{ride.Id}/status", new { status = "Accepted" })).StatusCode);
        return ride;
    }

    [Fact]
    public async Task Passengers_cancel_free_in_the_grace_period_or_when_the_driver_is_late_and_pay_a_quoted_fee_otherwise()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var admin = await Admin(f);
        using var customer = f.CreateClient();
        using var driver = f.CreateClient();
        var account = await Register(customer, f.Password);
        var driverAccount = await Driver(f, admin, driver);

        // Within two minutes of acceptance the quote is free and cancelling needs no confirmation.
        var first = await BookAndAccept(customer, driver);
        var quote = await Read<RideCancellationDto>(await customer.GetAsync($"/api/rides/{first.Id}/cancellation"));
        Assert.Equal(("grace", 0m), (quote.Code, quote.Fee));
        Assert.NotNull(quote.FreeUntil);
        var cancelled = await Read<RideDto>(await customer.PatchAsJsonAsync($"/api/rides/{first.Id}/status", new { status = "Cancelled", reason = "Plans changed" }));
        Assert.Equal((RideStatus.Cancelled, "Customer", "Plans changed", (decimal?)null), (cancelled.Status, cancelled.CancelledBy, cancelled.CancelReason, cancelled.CancellationFee));

        // After the grace period, with the driver on time, the fee must be confirmed at the quoted amount.
        var second = await BookAndAccept(customer, driver);
        await SetRide(f, second.Id, r => r.AcceptedAt = DateTimeOffset.UtcNow.AddMinutes(-3));
        quote = await Read<RideCancellationDto>(await customer.GetAsync($"/api/rides/{second.Id}/cancellation"));
        Assert.Equal(("fee", 0.50m), (quote.Code, quote.Fee));
        Assert.Equal(HttpStatusCode.Conflict, (await customer.PatchAsJsonAsync($"/api/rides/{second.Id}/status", new { status = "Cancelled" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await customer.PatchAsJsonAsync($"/api/rides/{second.Id}/status", new { status = "Cancelled", acceptFee = 0.25m })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await customer.PatchAsJsonAsync($"/api/rides/{second.Id}/status", new { status = "Cancelled", acceptFee = 0.5m, reason = "line\u0001break" })).StatusCode);
        await WithDb(f, async db => { db.Wallets.Add(new Wallet { UserId = account.User.Id, Demo = true, Balance = 10m }); await db.SaveChangesAsync(); });
        cancelled = await Read<RideDto>(await customer.PatchAsJsonAsync($"/api/rides/{second.Id}/status", new { status = "Cancelled", acceptFee = 0.5m }));
        Assert.Equal((0.50m, "Charged"), (cancelled.CancellationFee, cancelled.FeeStatus));
        await WithDb(f, async db =>
        {
            Assert.Equal(9.50m, (await db.Wallets.SingleAsync(w => w.UserId == account.User.Id)).Balance);
            var entry = await db.WalletEntries.SingleAsync(e => e.Reference == second.Id);
            Assert.Equal(("cancel-fee", -0.50m), (entry.Kind, entry.Amount));
            var earning = await db.Earnings.SingleAsync(e => e.OrderId == second.Id);
            Assert.Equal((driverAccount.User.Id, "RideCancel", 0.50m), (earning.UserId, earning.Source, earning.Gross));
            Assert.True((await db.Drivers.SingleAsync(d => d.UserId == driverAccount.User.Id)).IsAvailable);
        });

        // A driver who has not arrived ten minutes after accepting is late, so cancelling is free again.
        var third = await BookAndAccept(customer, driver);
        await SetRide(f, third.Id, r => r.AcceptedAt = DateTimeOffset.UtcNow.AddMinutes(-11));
        quote = await Read<RideCancellationDto>(await customer.GetAsync($"/api/rides/{third.Id}/cancellation"));
        Assert.Equal(("late", 0m), (quote.Code, quote.Fee));
        cancelled = await Read<RideDto>(await customer.PatchAsJsonAsync($"/api/rides/{third.Id}/status", new { status = "Cancelled" }));
        Assert.Null(cancelled.CancellationFee);

        // A scheduled ride stays free until five minutes before pickup, even after the grace period.
        var scheduled = await Read<RideDto>(await customer.PostAsJsonAsync("/api/rides", Booking() with { ScheduledFor = DateTimeOffset.UtcNow.AddMinutes(40) }));
        await SetRide(f, scheduled.Id, r => { r.Status = RideStatus.Accepted; r.AcceptedAt = DateTimeOffset.UtcNow.AddMinutes(-5); });
        quote = await Read<RideCancellationDto>(await customer.GetAsync($"/api/rides/{scheduled.Id}/cancellation"));
        Assert.Equal(("scheduled", 0m), (quote.Code, quote.Fee));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/rides/{scheduled.Id}/cancellation")).StatusCode);
    }

    [Fact]
    public async Task No_show_requires_arrival_and_a_wait_and_an_unpaid_fee_follows_the_next_booking()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var admin = await Admin(f);
        using var customer = f.CreateClient();
        using var driver = f.CreateClient();
        using var stranger = f.CreateClient();
        var account = await Register(customer, f.Password);
        await Driver(f, admin, driver);
        await Register(stranger, f.Password);

        var ride = await BookAndAccept(customer, driver);
        var noShow = new { status = "Cancelled", reason = "no-show" };
        Assert.Equal(HttpStatusCode.Conflict, (await driver.PatchAsJsonAsync($"/api/rides/{ride.Id}/status", noShow)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer.PostAsync($"/api/rides/{ride.Id}/at-pickup", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.PostAsync($"/api/rides/{ride.Id}/at-pickup", null)).StatusCode);

        // A recent shared location far from the pickup point cannot start the no-show wait.
        await SetRide(f, ride.Id, r => { r.DriverLatitude = 11.70; r.DriverLongitude = 104.92; r.DriverLocationUpdatedAt = DateTimeOffset.UtcNow; });
        Assert.Equal(HttpStatusCode.Conflict, (await driver.PostAsync($"/api/rides/{ride.Id}/at-pickup", null)).StatusCode);
        await SetRide(f, ride.Id, r => { r.DriverLatitude = 11.5601; r.DriverLongitude = 104.9201; });
        var arrived = await Read<RideDto>(await driver.PostAsync($"/api/rides/{ride.Id}/at-pickup", null));
        Assert.NotNull(arrived.ArrivedAt);
        await WithDb(f, async db => Assert.True(await db.PushNotices.AnyAsync(n => n.UserId == account.User.Id && n.Title == "Your driver is at the pickup point")));
        Assert.Equal(HttpStatusCode.Conflict, (await driver.PatchAsJsonAsync($"/api/rides/{ride.Id}/status", noShow)).StatusCode);
        var quote = await Read<RideCancellationDto>(await customer.GetAsync($"/api/rides/{ride.Id}/cancellation"));
        Assert.NotNull(quote.NoShowFrom);

        await SetRide(f, ride.Id, r => r.ArrivedAt = DateTimeOffset.UtcNow.AddMinutes(-6));
        var cancelled = await Read<RideDto>(await driver.PatchAsJsonAsync($"/api/rides/{ride.Id}/status", noShow));
        // No wallet, so the fee waits for the next booking.
        Assert.Equal(("Driver", "no-show", 0.50m, "Due"), (cancelled.CancelledBy, cancelled.CancelReason, cancelled.CancellationFee, cancelled.FeeStatus));

        var next = await Read<RideDto>(await customer.PostAsJsonAsync("/api/rides", Booking()));
        Assert.Equal(0.50m, next.CarriedFee);
        await WithDb(f, async db => Assert.Equal("Carried", (await db.Rides.SingleAsync(r => r.Id == ride.Id)).FeeStatus));
        // Cancelling the booking that carried the fee puts it back for the one after.
        Assert.Equal(HttpStatusCode.OK, (await customer.PatchAsJsonAsync($"/api/rides/{next.Id}/status", new { status = "Cancelled" })).StatusCode);
        await WithDb(f, async db =>
        {
            var old = await db.Rides.SingleAsync(r => r.Id == ride.Id);
            Assert.Equal(("Due", (Guid?)null), (old.FeeStatus, old.CarriedToRideId));
            Assert.Null((await db.Rides.SingleAsync(r => r.Id == next.Id)).CarriedFee);
        });

        var paidRide = await BookAndAccept(customer, driver);
        Assert.Equal(0.50m, paidRide.CarriedFee);
        foreach (var status in new[] { "InProgress", "Completed" })
            Assert.Equal(HttpStatusCode.OK, (await driver.PatchAsJsonAsync($"/api/rides/{paidRide.Id}/status", new { status })).StatusCode);
        var payment = await Read<PaymentDto>(await customer.PostAsJsonAsync("/api/payments", new PaymentRequest(paidRide.Id)));
        Assert.Equal(paidRide.Fare + 0.50m, payment.Amount);

        // A driver cancelling without reporting a no-show never charges the passenger.
        var free = await BookAndAccept(customer, driver);
        await SetRide(f, free.Id, r => r.AcceptedAt = DateTimeOffset.UtcNow.AddMinutes(-4));
        cancelled = await Read<RideDto>(await driver.PatchAsJsonAsync($"/api/rides/{free.Id}/status", new { status = "Cancelled", reason = "Flat tyre" }));
        Assert.Equal(("Driver", (decimal?)null), (cancelled.CancelledBy, cancelled.CancellationFee));
    }

    [Fact]
    public async Task Sos_keeps_one_alert_per_reporter_shares_the_trip_and_is_handled_by_operations()
    {
        await using var f = new ApiFactory();
        await f.InitializeDatabase();
        using var admin = await Admin(f);
        using var customer = f.CreateClient();
        using var driver = f.CreateClient();
        using var stranger = f.CreateClient();
        using var anonymous = f.CreateClient();
        var account = await Register(customer, f.Password);
        await Driver(f, admin, driver);
        await Register(stranger, f.Password);

        Assert.Null((await Read<SafetyController.ContactSettings>(await customer.GetAsync("/api/safety/contact"))).Contact);
        Assert.Equal(HttpStatusCode.BadRequest, (await customer.PutAsJsonAsync("/api/safety/contact", new { name = "Mum", phone = "12" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await customer.PutAsJsonAsync("/api/safety/contact", new { name = "Me", phone = account.User.PhoneNumber })).StatusCode);
        var contact = (await Read<SafetyController.ContactSettings>(await customer.PutAsJsonAsync("/api/safety/contact", new { name = "Sokha Chan", phone = "012 345 678" }))).Contact!;
        Assert.Equal(("Sokha Chan", "+85512345678"), (contact.Name, contact.Phone));

        var ride = await BookAndAccept(customer, driver);
        var sos = new { latitude = 11.5605, longitude = 104.9205, accuracy = 12.0, message = "Driver is taking a different road" };
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsJsonAsync($"/api/rides/{ride.Id}/sos", sos)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await customer.PostAsJsonAsync($"/api/rides/{ride.Id}/sos", new { latitude = 11.5 })).StatusCode);
        var raised = await Read<SafetyController.SafetyStatus>(await customer.PostAsJsonAsync($"/api/rides/{ride.Id}/sos", sos));
        Assert.Equal("Open", raised.Alert!.Status);
        Assert.NotNull(raised.ShareKey);
        Assert.Equal("Sokha Chan", raised.Contact!.Name);
        Assert.Contains(raised.Numbers, n => n.Number == "117");
        var again = await Read<SafetyController.SafetyStatus>(await customer.PostAsJsonAsync($"/api/rides/{ride.Id}/sos", new { }));
        Assert.Equal((raised.Alert.Id, raised.ShareKey), (again.Alert!.Id, again.ShareKey));
        Assert.Equal(HttpStatusCode.OK, (await anonymous.PostAsJsonAsync("/api/plus/track", new { key = raised.ShareKey })).StatusCode);

        // The driver can raise their own alert but never receives the passenger's trip link.
        var fromDriver = await Read<SafetyController.SafetyStatus>(await driver.PostAsJsonAsync($"/api/rides/{ride.Id}/sos", new { message = "Passenger is unwell" }));
        Assert.NotEqual(raised.Alert.Id, fromDriver.Alert!.Id);
        Assert.Null(fromDriver.ShareKey);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer.GetAsync("/api/admin/safety")).StatusCode);

        var queue = await Read<List<SafetyController.AdminAlert>>(await admin.GetAsync("/api/admin/safety"));
        Assert.Equal(2, queue.Count);
        var passengerAlert = queue.Single(a => a.Id == raised.Alert.Id);
        Assert.Equal(("Customer", account.User.PhoneNumber, "Driver is taking a different road", 11.5605),
            (passengerAlert.ReporterRole, passengerAlert.Reporter.Phone, passengerAlert.Message, passengerAlert.Latitude));
        Assert.Equal("+85512345678", passengerAlert.ReporterContact!.Phone);
        Assert.NotNull(passengerAlert.Driver);

        var handle = $"/api/admin/safety/{raised.Alert.Id}";
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(handle, new { action = "resolve" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(handle, new { action = "delete" })).StatusCode);
        Assert.Equal("Acknowledged", (await Read<SafetyController.AlertSummary>(await admin.PostAsJsonAsync(handle, new { action = "acknowledge" }))).Status);
        Assert.Equal("Acknowledged", (await Read<SafetyController.SafetyStatus>(await customer.GetAsync($"/api/rides/{ride.Id}/sos"))).Alert!.Status);
        // Pressing again after acknowledgement asks for help again.
        Assert.Equal("Open", (await Read<SafetyController.SafetyStatus>(await customer.PostAsJsonAsync($"/api/rides/{ride.Id}/sos", new { }))).Alert!.Status);
        Assert.Equal("Resolved", (await Read<SafetyController.AlertSummary>(await admin.PostAsJsonAsync(handle, new { action = "resolve", note = "Called the rider; they arrived safely." }))).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(handle, new { action = "acknowledge" })).StatusCode);
        Assert.Single(await Read<List<SafetyController.AdminAlert>>(await admin.GetAsync("/api/admin/safety")));
        Assert.Equal(2, (await Read<List<SafetyController.AdminAlert>>(await admin.GetAsync("/api/admin/safety?all=true"))).Count);
        await WithDb(f, async db => Assert.Equal(2, await db.AdminAudits.CountAsync(a => a.Resource == "safety" && a.TargetId == raised.Alert.Id)));

        // After resolution a new press opens a new alert.
        var newer = await Read<SafetyController.SafetyStatus>(await customer.PostAsJsonAsync($"/api/rides/{ride.Id}/sos", new { }));
        Assert.NotEqual(raised.Alert.Id, newer.Alert!.Id);

        // SOS closes 30 minutes after the ride ends.
        Assert.Equal(HttpStatusCode.OK, (await driver.PatchAsJsonAsync($"/api/rides/{ride.Id}/status", new { status = "Cancelled" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await customer.PostAsJsonAsync($"/api/rides/{ride.Id}/sos", new { })).StatusCode);
        Assert.Null((await Read<SafetyController.SafetyStatus>(await customer.GetAsync($"/api/rides/{ride.Id}/sos"))).ShareKey);
        await SetRide(f, ride.Id, r => r.CancelledAt = DateTimeOffset.UtcNow.AddMinutes(-31));
        Assert.Equal(HttpStatusCode.Conflict, (await customer.PostAsJsonAsync($"/api/rides/{ride.Id}/sos", new { })).StatusCode);
    }
}
