using Grab.Api.Data;
using Grab.Api.DTOs;
using Grab.Api.Interfaces;
using Grab.Api.Middleware;
using Grab.Api.Models;
using Grab.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Grab.Api.Controllers;

[ApiController, Route("api/merchants")]
public class MerchantsController(MerchantService merchants, IAuthService auth, IRideService rides) : ApiControllerBase
{
    [HttpPost("register"), EnableRateLimiting("auth")]
    public async Task<ActionResult<AuthResponse>> Register(MerchantRegisterRequest r, CancellationToken ct) =>
        StatusCode(201, await auth.RegisterMerchant(r, ct));

    [HttpPost("login"), EnableRateLimiting("auth")]
    // The role is checked before a session cookie is issued.
    public Task<AuthResponse> Login(LoginRequest r, CancellationToken ct) => auth.Login(r, ct, Role.Merchant);

    [Authorize(Roles = "Merchant"), HttpGet("me")]
    public Task<MerchantDashboardDto> Me(CancellationToken ct) => merchants.Dashboard(UserId, ct);

    [Authorize(Roles = "Merchant"), HttpGet("inventory")]
    public Task<object> Inventory(CancellationToken ct) => merchants.InventoryReport(UserId, ct);

    [Authorize(Roles = "Customer"), HttpGet("recommendations")]
    public Task<object> Recommendations(CancellationToken ct) => merchants.Recommendations(UserId, ct);

    [Authorize(Roles = "Merchant"), HttpGet("sales")]
    public Task<MerchantSalesDto> Sales(CancellationToken ct, int days = 7) => merchants.Sales(UserId, days, ct);

    [Authorize(Roles = "Merchant"), HttpPatch("me")]
    public Task<MerchantProfileDto> UpdateProfile(MerchantProfileRequest r, CancellationToken ct) => merchants.UpdateProfile(UserId, r, ct);

    [Authorize(Roles = "Merchant"), HttpGet("ride-requests")]
    public Task<MerchantRideInboxDto> RideRequests(CancellationToken ct) => rides.MerchantInbox(UserId, ct);

    [Authorize(Roles = "Merchant"), HttpPost("ride-requests/{id:guid}/response")]
    public Task<MerchantRideInboxDto> RespondRide(Guid id, MerchantRideResponseRequest r, CancellationToken ct) => rides.MerchantRespond(UserId, id, r.Accept, ct);

    [Authorize(Roles = "Merchant"), HttpPost("images"), RequestSizeLimit(MerchantService.MaxImageBytes + 65536)]
    public Task<MerchantImageDto> Upload(IFormFile file, CancellationToken ct) => merchants.Upload(UserId, file, ct);

    [Authorize(Roles = "Merchant"), HttpPost("listings")]
    public async Task<ActionResult<MerchantListingDto>> Create(MerchantListingRequest r, CancellationToken ct) =>
        StatusCode(201, await merchants.SaveListing(UserId, null, r, ct));

    [Authorize(Roles = "Merchant"), HttpPatch("listings/{id:guid}")]
    public Task<MerchantListingDto> Update(Guid id, MerchantListingRequest r, CancellationToken ct) => merchants.SaveListing(UserId, id, r, ct);

    [HttpGet("offers")]
    public Task<List<MerchantOfferDto>> Offers(MerchantServiceKind? service, CancellationToken ct, int page = 1, Guid? categoryId = null, string? search = null) => merchants.Offers(service, page, ct, categoryId, search);

    [HttpGet("stores")]
    public Task<List<MerchantStoreDto>> Stores(MerchantServiceKind? service, CancellationToken ct) => merchants.Stores(service, ct);

    [HttpGet("ride-areas")]
    public Task<List<RideMerchantAreaDto>> RideAreas(CancellationToken ct, int page = 1) => merchants.RideAreas(page, ct);

    [HttpGet("{id:guid}")]
    public Task<MerchantStorefrontDto> Storefront(Guid id, CancellationToken ct) => merchants.Storefront(id, ct);
}

[ApiController]
public class MerchantMediaController(GrabDbContext db, MerchantService merchants, BannerService homeBanners) : ControllerBase
{
    /// <summary>Admin-uploaded banners first (in their chosen order), then merchant-featured listings.</summary>
    [HttpGet("api/banners")]
    public async Task<List<BannerDto>> Banners(CancellationToken ct) =>
        [.. await homeBanners.Public(ct), .. await merchants.Banners(ct)];

    [HttpGet("api/banner-images/{id:guid}/{version:guid}")]
    public async Task<IActionResult> BannerImage(Guid id, Guid version, CancellationToken ct)
    {
        var image = await homeBanners.Image(id, version, ct);
        if (image is null) return NotFound();
        Response.Headers.XContentTypeOptions = "nosniff";
        // The URL changes whenever the picture is replaced, so it can be cached as immutable.
        Response.Headers.CacheControl = "public, max-age=86400, immutable";
        return File(image.Value.Data, image.Value.ContentType);
    }

    [HttpGet("api/merchant-images/{id:guid}")]
    public async Task<IActionResult> Image(Guid id, CancellationToken ct)
    {
        var image = await db.MerchantImages.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (image is null) return NotFound();
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "public, max-age=86400, immutable";
        return File(image.Data, image.ContentType);
    }
}
