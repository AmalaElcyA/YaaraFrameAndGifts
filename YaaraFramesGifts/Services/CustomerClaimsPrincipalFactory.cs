using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using YaaraFramesGifts.Models;

namespace YaaraFramesGifts.Services;

public sealed class CustomerClaimsPrincipalFactory(
    UserManager<CustomerUser> userManager,
    RoleManager<IdentityRole> roleManager,
    IOptions<IdentityOptions> optionsAccessor)
    : UserClaimsPrincipalFactory<CustomerUser, IdentityRole>(
        userManager,
        roleManager,
        optionsAccessor)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(CustomerUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        var nameClaim = identity.FindFirst(ClaimTypes.Name);
        if (nameClaim is not null)
        {
            identity.RemoveClaim(nameClaim);
        }

        identity.AddClaim(new Claim(ClaimTypes.Name, user.FullName));
        identity.AddClaim(new Claim(ClaimTypes.GivenName, user.FullName));
        if (!string.IsNullOrWhiteSpace(user.ProfilePictureUrl))
        {
            identity.AddClaim(new Claim("profile_picture", user.ProfilePictureUrl));
        }

        return identity;
    }
}
