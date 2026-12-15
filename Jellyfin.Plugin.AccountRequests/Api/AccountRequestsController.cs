using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.AccountRequests.Storage;
using Jellyfin.Plugin.AccountRequests.Web;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.AccountRequests.Api;

/// <summary>Public registration page + admin review API.</summary>
[ApiController]
[Route("AccountRequests")]
public class AccountRequestsController : ControllerBase
{
    private static readonly Regex UsernameRegex = new(
        "^[A-Za-z0-9][A-Za-z0-9._-]{2,31}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly ConcurrentDictionary<Guid, byte> Approving = new();
    private static readonly ConcurrentDictionary<string, List<DateTime>> RateWindow = new();

    private readonly IUserManager _userManager;
    private readonly ILogger<AccountRequestsController> _logger;

    public AccountRequestsController(
        IUserManager userManager,
        ILogger<AccountRequestsController> logger)
    {
        _userManager = userManager;
        _logger = logger;
    }

    private static RequestStore Store => RequestStore.Get(Plugin.Instance.DataFolderPath);

    private static PasswordRequestStore PasswordStore => PasswordRequestStore.Get(Plugin.Instance.DataFolderPath);

    private static Configuration.PluginConfiguration Config => Plugin.Instance.Configuration;

    // ---------------------------------------------------------------- pages

    /// <summary>Public request form.</summary>
    [HttpGet("Register")]
    [AllowAnonymous]
    public IActionResult RegisterPage()
    {
        return Content(StaticPages.Register, "text/html; charset=utf-8");
    }

    /// <summary>Public password help form (shown instead of Jellyfin's forgot password page).</summary>
    [HttpGet("Forgot")]
    [AllowAnonymous]
    public IActionResult ForgotPage()
    {
        return Content(StaticPages.Forgot, "text/html; charset=utf-8");
    }

    /// <summary>Admin review page (static shell; data calls require elevation).</summary>
    [HttpGet("Admin")]
    [AllowAnonymous]
    public IActionResult AdminPage()
    {
        Response.Headers.CacheControl = "no-store";
        return Content(StaticPages.Admin, "text/html; charset=utf-8");
    }

    /// <summary>Script injected into the Jellyfin sign-in screen.</summary>
    [HttpGet("api/login-button.js")]
    [AllowAnonymous]
    public IActionResult LoginButtonScript()
    {
        Response.Headers.CacheControl = "no-store";
        var flag = "window.__accountRequestsPasswordHelp = "
                   + (Config.PasswordHelpEnabled ? "true" : "false") + ";\n"
                   + "window.__accountRequestsMinPasswordLength = "
                   + Math.Max(6, Config.MinPasswordLength) + ";\n";
        return Content(flag + StaticPages.LoginButton, "text/javascript; charset=utf-8");
    }

    /// <summary>Public settings for the request form.</summary>
    [HttpGet("api/config")]
    [AllowAnonymous]
    public IActionResult PublicConfig()
    {
        return Ok(new
        {
            registrationOpen = Config.RegistrationOpen,
            welcomeMessage = Config.WelcomeMessage,
            minPasswordLength = Config.MinPasswordLength,
            passwordHelpEnabled = Config.PasswordHelpEnabled
        });
    }

    // ---------------------------------------------------------- registration

    /// <summary>Accepts a new account request.</summary>
    [HttpPost("api/register")]
    [AllowAnonymous]
    public IActionResult Register([FromBody] RegisterDto? body)
    {
        if (body is null)
        {
            return BadRequest(new { ok = false, message = "Invalid request." });
        }

        // Honeypot: real users never fill this in. Pretend everything worked.
        if (!string.IsNullOrWhiteSpace(body.Website))
        {
            return Ok(new
            {
                ok = true,
                id = Guid.Empty,
                status = "pending",
                message = "Your request was submitted."
            });
        }

        if (!Config.RegistrationOpen)
        {
            return StatusCode(403, new { ok = false, message = "Registration is currently closed." });
        }

        var username = (body.Username ?? string.Empty).Trim();
        var password = body.Password ?? string.Empty;

        if (!UsernameRegex.IsMatch(username))
        {
            return BadRequest(new
            {
                ok = false,
                message = "Username must be 3-32 characters using letters, numbers, dots, dashes or underscores, and start with a letter or number."
            });
        }

        var minLength = Math.Max(6, Config.MinPasswordLength);
        if (password.Length < minLength)
        {
            return BadRequest(new { ok = false, message = $"Password must be at least {minLength} characters." });
        }

        if (password.Length > 128)
        {
            return BadRequest(new { ok = false, message = "Password must be 128 characters or fewer." });
        }

        if (_userManager.GetUserByName(username) is not null)
        {
            return Conflict(new { ok = false, message = "That username is already taken." });
        }

        if (Store.HasPendingUsername(username))
        {
            return Conflict(new { ok = false, message = "A request for that username is already waiting for review." });
        }

        if (Store.CountPending() >= Config.MaxPendingRequests)
        {
            return StatusCode(429, new { ok = false, message = "Too many requests are waiting for review. Please try again later." });
        }

        var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        if (!RateAllow("register:" + ip))
        {
            return StatusCode(429, new { ok = false, message = "Too many attempts. Please wait a few minutes and try again." });
        }

        var note = string.IsNullOrWhiteSpace(body.Note) ? null : body.Note!.Trim();
        if (note is { Length: > 500 })
        {
            note = note[..500];
        }

        var userAgent = Request.Headers.UserAgent.ToString();
        if (userAgent.Length > 300)
        {
            userAgent = userAgent[..300];
        }

        var request = Store.Add(username, SecretBox.Protect(password), note, ip, userAgent);
        _logger.LogInformation("Account request {RequestId} for {Username} from {Ip}", request.Id, username, ip);

        return Ok(new
        {
            ok = true,
            id = request.Id,
            status = "pending",
            message = "Your request was submitted. An administrator will review it."
        });
    }

    // ------------------------------------------------------- password help

    /// <summary>Accepts a request from someone who cannot sign in, with the password they want.</summary>
    [HttpPost("api/forgot")]
    [AllowAnonymous]
    public IActionResult Forgot([FromBody] ForgotDto? body)
    {
        if (body is null)
        {
            return BadRequest(new { ok = false, message = "Invalid request." });
        }

        // Honeypot: pretend it worked.
        if (!string.IsNullOrWhiteSpace(body.Website))
        {
            return Ok(new { ok = true, message = "Your request was sent." });
        }

        if (!Config.PasswordHelpEnabled)
        {
            return StatusCode(403, new { ok = false, message = "Password help is turned off on this server. Please contact the administrator another way." });
        }

        var username = (body.Username ?? string.Empty).Trim();
        if (!UsernameRegex.IsMatch(username))
        {
            return BadRequest(new { ok = false, message = "Enter the username you sign in with." });
        }

        var password = body.NewPassword ?? string.Empty;
        var minLength = Math.Max(6, Config.MinPasswordLength);
        if (password.Length < minLength)
        {
            return BadRequest(new { ok = false, message = $"Choose a new password of at least {minLength} characters." });
        }

        if (password.Length > 128)
        {
            return BadRequest(new { ok = false, message = "Password must be 128 characters or fewer." });
        }

        var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        if (!RateAllow("forgot:" + ip))
        {
            return StatusCode(429, new { ok = false, message = "Too many attempts. Please wait a few minutes and try again." });
        }

        if (PasswordStore.HasPendingUsername(username))
        {
            return Ok(new
            {
                ok = true,
                status = "pending",
                message = "A request for that username is already waiting for an administrator."
            });
        }

        if (PasswordStore.CountPending() >= Config.MaxPendingRequests)
        {
            return StatusCode(429, new { ok = false, message = "Too many requests are waiting for review. Please try again later." });
        }

        var note = string.IsNullOrWhiteSpace(body.Note) ? null : body.Note!.Trim();
        if (note is { Length: > 500 })
        {
            note = note[..500];
        }

        var userAgent = Request.Headers.UserAgent.ToString();
        if (userAgent.Length > 300)
        {
            userAgent = userAgent[..300];
        }

        var request = PasswordStore.Add(username, null, note, SecretBox.Protect(password), ip, userAgent);
        _logger.LogInformation("Password change request {RequestId} for {Username} from {Ip}", request.Id, username, ip);

        return Ok(new
        {
            ok = true,
            status = "pending",
            message = "Your request was sent. An administrator will review it and activate the password you chose."
        });
    }

    /// <summary>Lets a signed-in user ask an administrator to activate a password they chose.</summary>
    [HttpPost("api/password-change")]
    [Authorize]
    public IActionResult RequestPasswordChange([FromBody] PasswordChangeDto? body)
    {
        if (!Config.PasswordHelpEnabled)
        {
            return StatusCode(403, new { ok = false, message = "Password help is turned off on this server." });
        }

        var user = CurrentUser();
        if (user is null)
        {
            return Unauthorized(new { ok = false, message = "Sign in first." });
        }

        var password = body?.NewPassword ?? string.Empty;
        var minLength = Math.Max(6, Config.MinPasswordLength);
        if (password.Length < minLength)
        {
            return BadRequest(new { ok = false, message = $"Choose a new password of at least {minLength} characters." });
        }

        if (password.Length > 128)
        {
            return BadRequest(new { ok = false, message = "Password must be 128 characters or fewer." });
        }

        if (!RateAllow("password-change:" + user.Id))
        {
            return StatusCode(429, new { ok = false, message = "Too many attempts. Please wait a few minutes and try again." });
        }

        if (PasswordStore.HasPendingForUser(user.Id, user.Username))
        {
            return Conflict(new { ok = false, message = "A password change request is already waiting for an administrator." });
        }

        if (PasswordStore.CountPending() >= Config.MaxPendingRequests)
        {
            return StatusCode(429, new { ok = false, message = "Too many requests are waiting for review. Please try again later." });
        }

        var note = string.IsNullOrWhiteSpace(body!.Note) ? null : body.Note!.Trim();
        if (note is { Length: > 500 })
        {
            note = note[..500];
        }

        var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var userAgent = Request.Headers.UserAgent.ToString();
        if (userAgent.Length > 300)
        {
            userAgent = userAgent[..300];
        }

        var request = PasswordStore.Add(user.Username, user.Id, note, SecretBox.Protect(password), ip, userAgent);
        _logger.LogInformation(
            "Password change request {RequestId} from signed-in user {Username}",
            request.Id,
            user.Username);

        return Ok(new
        {
            ok = true,
            status = "pending",
            message = "Your request was sent. An administrator will activate the password you chose."
        });
    }

    /// <summary>Returns the signed-in user's latest password change request.</summary>
    [HttpGet("api/password-change/mine")]
    [Authorize]
    public IActionResult MyPasswordChangeRequest()
    {
        Response.Headers.CacheControl = "no-store";

        var user = CurrentUser();
        if (user is null)
        {
            return Unauthorized(new { ok = false, message = "Sign in first." });
        }

        var request = PasswordStore.LatestForUser(user.Id, user.Username);
        if (request is null)
        {
            return Ok(new { ok = true, status = "none", message = "You have not requested a password change." });
        }

        return Ok(new
        {
            ok = true,
            id = request.Id,
            status = request.Status.ToLowerInvariant(),
            note = request.Note,
            createdUtc = request.CreatedUtc,
            decidedUtc = request.DecidedUtc,
            decidedBy = request.DecidedBy,
            rejectReason = request.RejectReason
        });
    }

    /// <summary>Lets the requester poll the status of their own request.</summary>
    [HttpGet("api/status/{id:guid}")]
    [AllowAnonymous]
    public IActionResult Status(Guid id)
    {
        var request = Store.Get(id);
        if (request is null)
        {
            return NotFound(new { ok = false, message = "Request not found." });
        }

        string message;
        if (string.Equals(request.Status, "Approved", StringComparison.OrdinalIgnoreCase))
        {
            message = "Your account has been approved. You can sign in now.";
        }
        else if (string.Equals(request.Status, "Rejected", StringComparison.OrdinalIgnoreCase))
        {
            message = string.IsNullOrWhiteSpace(request.RejectReason)
                ? "Your request was declined."
                : "Your request was declined: " + request.RejectReason;
        }
        else
        {
            message = "Your request is waiting for an administrator.";
        }

        return Ok(new
        {
            ok = true,
            status = request.Status.ToLowerInvariant(),
            reason = request.Status.Equals("Rejected", StringComparison.OrdinalIgnoreCase) ? request.RejectReason : null,
            message
        });
    }

    // ---------------------------------------------------------------- admin

    /// <summary>Lists every request, including the password the person chose.</summary>
    [HttpGet("api/admin/requests")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public IActionResult List()
    {
        Response.Headers.CacheControl = "no-store";

        var items = Store.All()
            .OrderBy(r => string.Equals(r.Status, "Pending", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenByDescending(r => r.CreatedUtc)
            .Select(r => new
            {
                id = r.Id,
                username = r.Username,
                password = SecretBox.TryUnprotect(r.PasswordCipher),
                note = r.Note,
                status = r.Status,
                createdUtc = r.CreatedUtc,
                decidedUtc = r.DecidedUtc,
                decidedBy = r.DecidedBy,
                rejectReason = r.RejectReason,
                createdIp = r.CreatedIp,
                error = r.Error
            })
            .ToList();

        return Ok(items);
    }

    /// <summary>Creates the Jellyfin account for a pending request.</summary>
    [HttpPost("api/admin/requests/{id:guid}/approve")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public async Task<IActionResult> Approve(Guid id)
    {
        var request = Store.Get(id);
        if (request is null)
        {
            return NotFound(new { ok = false, message = "Request not found." });
        }

        if (!string.Equals(request.Status, "Pending", StringComparison.OrdinalIgnoreCase))
        {
            return Conflict(new { ok = false, message = $"This request is already {request.Status.ToLowerInvariant()}." });
        }

        if (!Approving.TryAdd(id, 0))
        {
            return Conflict(new { ok = false, message = "This request is already being processed." });
        }

        try
        {
            if (_userManager.GetUserByName(request.Username) is not null)
            {
                Store.Mutate(id, r => r.Error = "A user with this name already exists.");
                return Conflict(new { ok = false, message = "A Jellyfin user with that name already exists." });
            }

            var password = SecretBox.TryUnprotect(request.PasswordCipher);
            if (string.IsNullOrEmpty(password))
            {
                Store.Mutate(id, r => r.Error = "The stored password could not be decrypted.");
                return StatusCode(500, new { ok = false, message = "The stored password could not be decrypted. Reject the request and ask the person to submit a new one." });
            }

            User? created = null;
            try
            {
                created = await _userManager.CreateUserAsync(request.Username).ConfigureAwait(false);
                await _userManager.ChangePassword(created.Id, password).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not create user {Username} for request {RequestId}", request.Username, id);

                if (created is not null)
                {
                    try
                    {
                        await _userManager.DeleteUserAsync(created.Id).ConfigureAwait(false);
                    }
                    catch (Exception cleanup)
                    {
                        _logger.LogWarning(cleanup, "Could not clean up partially created user {Username}", request.Username);
                    }
                }

                Store.Mutate(id, r => r.Error = ex.Message);
                return StatusCode(500, new { ok = false, message = "Could not create the account: " + ex.Message });
            }

            var actor = User?.Identity?.Name;
            if (string.IsNullOrWhiteSpace(actor))
            {
                actor = "administrator";
            }

            Store.Mutate(id, r =>
            {
                r.Status = "Approved";
                r.DecidedUtc = DateTime.UtcNow;
                r.DecidedBy = actor;
                r.ApprovedUserId = created!.Id.ToString();
                r.Error = null;
            });

            _logger.LogInformation("Approved account request {RequestId}: created user {Username}", id, request.Username);
            return Ok(new { ok = true });
        }
        finally
        {
            Approving.TryRemove(id, out _);
        }
    }

    /// <summary>Marks a request as rejected.</summary>
    [HttpPost("api/admin/requests/{id:guid}/reject")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public IActionResult Reject(Guid id, [FromBody] RejectDto? body)
    {
        var request = Store.Get(id);
        if (request is null)
        {
            return NotFound(new { ok = false, message = "Request not found." });
        }

        var actor = User?.Identity?.Name;
        if (string.IsNullOrWhiteSpace(actor))
        {
            actor = "administrator";
        }

        var reason = string.IsNullOrWhiteSpace(body?.Reason) ? null : body!.Reason!.Trim();
        if (reason is { Length: > 300 })
        {
            reason = reason[..300];
        }

        Store.Mutate(id, r =>
        {
            r.Status = "Rejected";
            r.DecidedUtc = DateTime.UtcNow;
            r.DecidedBy = actor;
            r.RejectReason = reason;
            r.Error = null;
        });

        _logger.LogInformation("Rejected account request {RequestId} for {Username}", id, request.Username);
        return Ok(new { ok = true });
    }

    /// <summary>Deletes a request record (does not delete the Jellyfin user).</summary>
    [HttpDelete("api/admin/requests/{id:guid}")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public IActionResult Delete(Guid id)
    {
        if (!Store.Remove(id))
        {
            return NotFound(new { ok = false, message = "Request not found." });
        }

        return Ok(new { ok = true });
    }

    // ------------------------------------------------------ password admin

    /// <summary>Lists password help requests, including temporary passwords after a reset.</summary>
    [HttpGet("api/admin/password-requests")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public IActionResult ListPasswordRequests()
    {
        Response.Headers.CacheControl = "no-store";

        var items = PasswordStore.All()
            .OrderBy(r => string.Equals(r.Status, "Pending", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenByDescending(r => r.CreatedUtc)
            .Select(r =>
            {
                var user = (r.UserId is Guid userId ? _userManager.GetUserById(userId) : null)
                           ?? _userManager.GetUserByName(r.Username);
                return new
                {
                    id = r.Id,
                    username = r.Username,
                    userId = r.UserId,
                    note = r.Note,
                    status = r.Status,
                    createdUtc = r.CreatedUtc,
                    decidedUtc = r.DecidedUtc,
                    decidedBy = r.DecidedBy,
                    rejectReason = r.RejectReason,
                    createdIp = r.CreatedIp,
                    error = r.Error,
                    userExists = user is not null,
                    hasRequestedPassword = !string.IsNullOrWhiteSpace(r.RequestedPasswordCipher),
                    newPassword = SecretBox.TryUnprotect(r.RequestedPasswordCipher)
                                  ?? SecretBox.TryUnprotect(r.TempPasswordCipher)
                };
            })
            .ToList();

        return Ok(items);
    }

    /// <summary>Applies the password the user chose and marks the request resolved.</summary>
    [HttpPost("api/admin/password-requests/{id:guid}/approve")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public async Task<IActionResult> ApprovePasswordRequest(Guid id)
    {
        var request = PasswordStore.Get(id);
        if (request is null)
        {
            return NotFound(new { ok = false, message = "Request not found." });
        }

        if (!string.Equals(request.Status, "Pending", StringComparison.OrdinalIgnoreCase))
        {
            return Conflict(new { ok = false, message = $"This request is already {request.Status.ToLowerInvariant()}." });
        }

        var chosen = SecretBox.TryUnprotect(request.RequestedPasswordCipher);
        if (string.IsNullOrWhiteSpace(chosen))
        {
            return Conflict(new { ok = false, message = "This request has no password chosen by the user. Use Reset password instead." });
        }

        var user = (request.UserId is Guid userId ? _userManager.GetUserById(userId) : null)
                   ?? _userManager.GetUserByName(request.Username);
        if (user is null)
        {
            PasswordStore.Mutate(id, r => r.Error = "No Jellyfin user has this name.");
            return Conflict(new { ok = false, message = "There is no Jellyfin user with that username." });
        }

        try
        {
            await _userManager.ChangePassword(user.Id, chosen).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not apply the requested password for {Username} (request {RequestId})", user.Username, id);
            PasswordStore.Mutate(id, r => r.Error = ex.Message);
            return StatusCode(500, new { ok = false, message = "Could not change the password: " + ex.Message });
        }

        var actor = User?.Identity?.Name;
        if (string.IsNullOrWhiteSpace(actor))
        {
            actor = "administrator";
        }

        PasswordStore.Mutate(id, r =>
        {
            r.Status = "Resolved";
            r.DecidedUtc = DateTime.UtcNow;
            r.DecidedBy = actor;
            r.Username = user.Username;
            r.Error = null;
        });

        _logger.LogInformation("Applied the requested password for {Username} (request {RequestId})", user.Username, id);
        return Ok(new { ok = true });
    }

    /// <summary>Generates a new temporary password for the user and marks the request resolved.</summary>
    [HttpPost("api/admin/password-requests/{id:guid}/reset")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public async Task<IActionResult> ResetPassword(Guid id)
    {
        var request = PasswordStore.Get(id);
        if (request is null)
        {
            return NotFound(new { ok = false, message = "Request not found." });
        }

        if (!string.Equals(request.Status, "Pending", StringComparison.OrdinalIgnoreCase))
        {
            return Conflict(new { ok = false, message = $"This request is already {request.Status.ToLowerInvariant()}." });
        }

        if (!string.IsNullOrWhiteSpace(request.RequestedPasswordCipher))
        {
            return Conflict(new { ok = false, message = "The user chose a password for this request. Approve it instead of resetting." });
        }

        var user = (request.UserId is Guid userId ? _userManager.GetUserById(userId) : null)
                   ?? _userManager.GetUserByName(request.Username);
        if (user is null)
        {
            PasswordStore.Mutate(id, r => r.Error = "No Jellyfin user has this name.");
            return Conflict(new { ok = false, message = "There is no Jellyfin user with that username." });
        }

        var temporary = TemporaryPassword.Create();
        try
        {
            await _userManager.ChangePassword(user.Id, temporary).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not reset the password for {Username} (request {RequestId})", request.Username, id);
            PasswordStore.Mutate(id, r => r.Error = ex.Message);
            return StatusCode(500, new { ok = false, message = "Could not reset the password: " + ex.Message });
        }

        var actor = User?.Identity?.Name;
        if (string.IsNullOrWhiteSpace(actor))
        {
            actor = "administrator";
        }

        PasswordStore.Mutate(id, r =>
        {
            r.Status = "Resolved";
            r.DecidedUtc = DateTime.UtcNow;
            r.DecidedBy = actor;
            r.Username = user.Username;
            r.TempPasswordCipher = SecretBox.Protect(temporary);
            r.Error = null;
        });

        _logger.LogInformation("Reset the password for {Username} after password request {RequestId}", request.Username, id);
        return Ok(new { ok = true, password = temporary });
    }

    /// <summary>Marks a password help request as rejected.</summary>
    [HttpPost("api/admin/password-requests/{id:guid}/reject")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public IActionResult RejectPasswordRequest(Guid id, [FromBody] RejectDto? body)
    {
        var request = PasswordStore.Get(id);
        if (request is null)
        {
            return NotFound(new { ok = false, message = "Request not found." });
        }

        var actor = User?.Identity?.Name;
        if (string.IsNullOrWhiteSpace(actor))
        {
            actor = "administrator";
        }

        var reason = string.IsNullOrWhiteSpace(body?.Reason) ? null : body!.Reason!.Trim();
        if (reason is { Length: > 300 })
        {
            reason = reason[..300];
        }

        PasswordStore.Mutate(id, r =>
        {
            r.Status = "Rejected";
            r.DecidedUtc = DateTime.UtcNow;
            r.DecidedBy = actor;
            r.RejectReason = reason;
            r.Error = null;
        });

        _logger.LogInformation("Rejected password help request {RequestId} for {Username}", id, request.Username);
        return Ok(new { ok = true });
    }

    /// <summary>Deletes a password help request record (does not change the user's password).</summary>
    [HttpDelete("api/admin/password-requests/{id:guid}")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public IActionResult DeletePasswordRequest(Guid id)
    {
        if (!PasswordStore.Remove(id))
        {
            return NotFound(new { ok = false, message = "Request not found." });
        }

        return Ok(new { ok = true });
    }

    /// <summary>Reads plugin settings.</summary>
    [HttpGet("api/admin/settings")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public IActionResult GetSettings()
    {
        return Ok(new
        {
            registrationOpen = Config.RegistrationOpen,
            welcomeMessage = Config.WelcomeMessage,
            minPasswordLength = Config.MinPasswordLength,
            maxPendingRequests = Config.MaxPendingRequests,
            passwordHelpEnabled = Config.PasswordHelpEnabled,
            retentionDays = Config.RetentionDays
        });
    }

    /// <summary>Updates plugin settings.</summary>
    [HttpPost("api/admin/settings")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public IActionResult SaveSettings([FromBody] SettingsDto? body)
    {
        if (body is null)
        {
            return BadRequest(new { ok = false, message = "Invalid settings." });
        }

        var config = Config;
        config.RegistrationOpen = body.RegistrationOpen;
        config.WelcomeMessage = string.IsNullOrWhiteSpace(body.WelcomeMessage)
            ? "Request an account on this server."
            : body.WelcomeMessage!.Trim();
        config.MinPasswordLength = Math.Clamp(body.MinPasswordLength, 6, 64);
        config.MaxPendingRequests = Math.Clamp(body.MaxPendingRequests, 1, 1000);
        config.PasswordHelpEnabled = body.PasswordHelpEnabled;
        config.RetentionDays = Math.Clamp(body.RetentionDays, 1, 365);
        Plugin.Instance.SaveConfiguration();

        var cutoff = DateTime.UtcNow.AddDays(-config.RetentionDays);
        Store.PurgeDecided(cutoff);
        PasswordStore.PurgeDecided(cutoff);

        return Ok(new
        {
            ok = true,
            registrationOpen = config.RegistrationOpen,
            welcomeMessage = config.WelcomeMessage,
            minPasswordLength = config.MinPasswordLength,
            maxPendingRequests = config.MaxPendingRequests,
            passwordHelpEnabled = config.PasswordHelpEnabled,
            retentionDays = config.RetentionDays
        });
    }

    // ---------------------------------------------------------------- helpers

    private User? CurrentUser()
    {
        var name = User?.Identity?.Name;
        return string.IsNullOrWhiteSpace(name) ? null : _userManager.GetUserByName(name);
    }
    private static bool RateAllow(string key)
    {
        var now = DateTime.UtcNow;
        var window = RateWindow.GetOrAdd(key, _ => new List<DateTime>());
        lock (window)
        {
            window.RemoveAll(t => now - t > TimeSpan.FromMinutes(10));
            if (window.Count >= 5)
            {
                return false;
            }

            window.Add(now);
            return true;
        }
    }

    /// <summary>Body for a new request.</summary>
    public sealed class RegisterDto
    {
        public string? Username { get; set; }
        public string? Password { get; set; }
        public string? Note { get; set; }
        public string? Website { get; set; }
    }

    /// <summary>Body for a password change request.</summary>
    public sealed class ForgotDto
    {
        public string? Username { get; set; }
        public string? NewPassword { get; set; }
        public string? Note { get; set; }
        public string? Website { get; set; }
    }

    /// <summary>Body for a signed-in password change request.</summary>
    public sealed class PasswordChangeDto
    {
        public string? NewPassword { get; set; }
        public string? Note { get; set; }
    }

    /// <summary>Body for a rejection.</summary>
    public sealed class RejectDto
    {
        public string? Reason { get; set; }
    }

    /// <summary>Body for settings updates.</summary>
    public sealed class SettingsDto
    {
        public bool RegistrationOpen { get; set; }
        public string? WelcomeMessage { get; set; }
        public int MinPasswordLength { get; set; }
        public int MaxPendingRequests { get; set; }
        public bool PasswordHelpEnabled { get; set; }
        public int RetentionDays { get; set; }
    }
}
