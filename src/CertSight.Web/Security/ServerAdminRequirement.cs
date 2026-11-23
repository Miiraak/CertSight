using Microsoft.AspNetCore.Authorization;

namespace CertSight.Web.Security;

/// <summary>
/// The Worker and the database are shared by every MSP account of the installation: only the administrators of the
/// account that owns the installation (the oldest one) may manage them.
/// </summary>
public sealed class ServerAdminRequirement : IAuthorizationRequirement;
