using EnterpriseContentOrganizerAPI.Data;
using EnterpriseContentOrganizerAPI.Models;
using EnterpriseContentOrganizerAPI.Service;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MimeKit;
using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;

namespace EnterpriseContentOrganizerAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class ServiceStatusController : ControllerBase
    {
        private readonly DataDbContext _db;
        private readonly IFileStorageService _storage;
        private readonly IConfiguration _configuration;
        private readonly ILogger<ServiceStatusController> _logger;

        public ServiceStatusController(DataDbContext db, IFileStorageService storage,
            IConfiguration configuration, ILogger<ServiceStatusController> logger)
        {
            _db = db;
            _storage = storage;
            _configuration = configuration;
            _logger = logger;
        }

        // Called once when the login page is opened. Exposes status only, never infrastructure details.
        [AllowAnonymous]
        [HttpGet("status")]
        public async Task<IActionResult> GetStatus()
        {
            var sqlAvailable = false;
            var blobAvailable = false;
            try { sqlAvailable = await _db.Database.CanConnectAsync(); }
            catch (Exception ex) { _logger.LogWarning(ex, "SQL availability check failed."); }

            try { blobAvailable = await _storage.CheckAvailabilityAsync(); }
            catch (Exception ex) { _logger.LogWarning(ex, "Blob availability check failed."); }

            var latest = await TryGetLatestAnnouncement();
            return Ok(new
            {
                apiAvailable = true,
                sqlAvailable,
                blobAvailable,
                message = !sqlAvailable
                    ? "DocFlexly is experiencing a temporary database connectivity issue. Please try again later."
                    : !blobAvailable
                        ? "Document storage is temporarily unavailable. Document upload and download may be affected."
                        : (string)null,
                announcement = latest == null ? null : new {
                    latest.Id, latest.Subject, latest.Message, latest.CreatedUtc, latest.StartsUtc, latest.EndsUtc, latest.ExpiresUtc
                }
            });
        }

        [AllowAnonymous]
        [HttpGet("announcement")]
        public async Task<IActionResult> GetAnnouncement()
        {
            var latest = await TryGetLatestAnnouncement();
            if (latest == null) return NoContent();
            return Ok(new { latest.Id, latest.Subject, latest.Message, latest.CreatedUtc, latest.StartsUtc, latest.EndsUtc, latest.ExpiresUtc });
        }

        [Authorize]
        [HttpPost("announcement")]
        public async Task<IActionResult> SendAnnouncement([FromBody] DowntimeAlertRequest request)
        {
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity?.Name;
            var admin = await _db.loginAccount.FirstOrDefaultAsync(x =>
                x.Username == username && x.IsActive == true && x.IsSuperAdmin == true);
            if (admin == null) return Forbid();

            if (request == null || string.IsNullOrWhiteSpace(request.Subject) ||
                string.IsNullOrWhiteSpace(request.Message))
                return BadRequest(new { message = "Subject and message are required." });
            if (request.Subject.Trim().Length > 180 || request.Message.Trim().Length > 4000)
                return BadRequest(new { message = "Subject must be 180 characters or fewer and message 4,000 characters or fewer." });
            if (!request.StartsUtc.HasValue || !request.EndsUtc.HasValue || request.EndsUtc.Value <= request.StartsUtc.Value)
                return BadRequest(new { message = "A valid downtime start and end date/time are required. The end must be later than the start." });

            // A newly published notice replaces the previous active notice.
            var previousAnnouncements = await _db.DowntimeAnnouncements
                .Where(x => x.IsActive).ToListAsync();
            foreach (var previous in previousAnnouncements)
                previous.IsActive = false;

            var announcement = new DowntimeAnnouncement
            {
                Subject = request.Subject.Trim(),
                Message = request.Message.Trim(),
                CreatedUtc = DateTimeOffset.UtcNow,
                StartsUtc = request.StartsUtc.Value,
                EndsUtc = request.EndsUtc.Value,
                ExpiresUtc = request.EndsUtc.Value,
                CreatedByLoginAccountId = admin.LoginAccountID,
                IsActive = true
            };
            _db.DowntimeAnnouncements.Add(announcement);
            await _db.SaveChangesAsync();

            var recipients = await _db.loginAccount
                .Where(x => x.IsActive == true && x.EmailAddress != null && x.EmailAddress.Trim() != "")
                .Select(x => x.EmailAddress).Distinct().ToListAsync();

            var sent = 0;
            var failed = 0;
            foreach (var email in recipients)
            {
                var emailBody = announcement.Message + Environment.NewLine + Environment.NewLine +
                    "Scheduled downtime: " + announcement.StartsUtc.ToString("dd MMM yyyy, hh:mm tt zzz") +
                    " to " + announcement.EndsUtc.ToString("dd MMM yyyy, hh:mm tt zzz") +
                    " (time zone as selected by the administrator).";
                if (await SendEmailAsync(email, announcement.Subject, emailBody))
                    sent++;
                else
                    failed++;
            }

            return Ok(new {
                message = "Downtime announcement published.",
                announcementId = announcement.Id,
                recipientCount = recipients.Count,
                emailsSent = sent,
                emailsFailed = failed
            });
        }

        private async Task<DowntimeAnnouncement> TryGetLatestAnnouncement()
        {
            try
            {
                var now = DateTimeOffset.UtcNow;
                return await _db.DowntimeAnnouncements
                    .Where(x => x.IsActive && (!x.ExpiresUtc.HasValue || x.ExpiresUtc > now))
                    .OrderByDescending(x => x.CreatedUtc)
                    .FirstOrDefaultAsync();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not retrieve downtime announcement. Ensure the downtime table has been created.");
                return null;
            }
        }

        private async Task<bool> SendEmailAsync(string recipient, string subject, string body)
        {
            var host = _configuration["Email:SmtpHost"];
            var from = _configuration["Email:From"];
            var username = _configuration["Email:Username"];
            var password = _configuration["Email:Password"];
            if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(from) ||
                string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password) ||
                !int.TryParse(_configuration["Email:SmtpPort"], out var port))
            {
                _logger.LogError("Downtime email is not configured. Check Email SMTP settings.");
                return false;
            }

            try
            {
                var message = new MimeMessage();
                message.From.Add(MailboxAddress.Parse(from));
                message.To.Add(MailboxAddress.Parse(recipient));
                message.Subject = subject;
                message.Body = new TextPart("plain") { Text = body };
                using (var smtp = new SmtpClient())
                {
                    var socket = port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
                    await smtp.ConnectAsync(host, port, socket);
                    await smtp.AuthenticateAsync(username, password);
                    await smtp.SendAsync(message);
                    await smtp.DisconnectAsync(true);
                }
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send downtime notification to {Recipient}.", recipient);
                return false;
            }
        }
    }

    public class DowntimeAlertRequest
    {
        public string Subject { get; set; }
        public string Message { get; set; }
        public DateTimeOffset? StartsUtc { get; set; }
        public DateTimeOffset? EndsUtc { get; set; }
    }
}
