using EnterpriseContentOrganizerAPI.Data;
using EnterpriseContentOrganizerAPI.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;

namespace EnterpriseContentOrganizerAPI.Controllers
{
    [ApiController]
    [Authorize]
    [Route("Audit")]
    public class AuditController : ControllerBase
    {
        private readonly DataDbContext _db;
        public AuditController(DataDbContext db) { _db = db; }

        private async Task<LoginAccount> CurrentAccount()
        {
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity?.Name;
            if (string.IsNullOrWhiteSpace(username)) return null;
            return await _db.loginAccount.FirstOrDefaultAsync(x => x.Username == username && x.IsActive == true);
        }

        [HttpGet("Logs")]
        public async Task<IActionResult> GetLogs([FromQuery] long enterpriseId,
            [FromQuery] DateTime? fromDate, [FromQuery] DateTime? toDate,
            [FromQuery] string category, [FromQuery] string search,
            [FromQuery] int page = 1, [FromQuery] int pageSize = 50,
            [FromQuery] string sortBy = "occurredUtc", [FromQuery] string sortDirection = "desc")
        {
            var account = await CurrentAccount();
            if (account == null) return Unauthorized();
            if (enterpriseId <= 0) return BadRequest(new { message = "A valid enterprise is required." });

            var linked = await _db.LoginAccountEnterPrise.AnyAsync(x =>
                x.LoginAccountID == account.LoginAccountID && x.EnterPriseID == enterpriseId && x.IsActive == true);
            if (!linked && account.IsSuperAdmin != true) return Forbid();

            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 10, 100);

            var query = _db.AuditLogs.AsNoTracking().Where(x => x.EnterpriseId == enterpriseId);
            // The UI sends UTC instants for the selected browser-local calendar-day
            // boundaries. Compare the full timestamps; truncating to .Date loses the
            // timezone conversion and can include/exclude events on the wrong day.
            if (fromDate.HasValue) query = query.Where(x => x.OccurredUtc >= fromDate.Value);
            if (toDate.HasValue) query = query.Where(x => x.OccurredUtc < toDate.Value);
            if (fromDate.HasValue && toDate.HasValue && fromDate.Value >= toDate.Value)
                return BadRequest(new { message = "The end date must be on or after the start date." });
            if (!string.IsNullOrWhiteSpace(category))
                query = query.Where(x => x.Category == category);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                query = query.Where(x =>
                    (x.ActorName != null && x.ActorName.Contains(term)) ||
                    (x.Action != null && x.Action.Contains(term)) ||
                    (x.EntityName != null && x.EntityName.Contains(term)) ||
                    (x.Details != null && x.Details.Contains(term)));
            }

            var total = await query.CountAsync();
            var descending = !string.Equals(sortDirection, "asc", StringComparison.OrdinalIgnoreCase);
            IOrderedQueryable<AuditLog> ordered = (sortBy ?? "").ToLowerInvariant() switch
            {
                "user" => descending ? query.OrderByDescending(x => x.ActorName) : query.OrderBy(x => x.ActorName),
                "category" => descending ? query.OrderByDescending(x => x.Category) : query.OrderBy(x => x.Category),
                "action" => descending ? query.OrderByDescending(x => x.Action) : query.OrderBy(x => x.Action),
                "item" => descending ? query.OrderByDescending(x => x.EntityName) : query.OrderBy(x => x.EntityName),
                "details" => descending ? query.OrderByDescending(x => x.Details) : query.OrderBy(x => x.Details),
                _ => descending ? query.OrderByDescending(x => x.OccurredUtc) : query.OrderBy(x => x.OccurredUtc)
            };
            var rows = await ordered.ThenByDescending(x => x.Id)
                .Skip((page - 1) * pageSize).Take(pageSize)
                .Select(x => new {
                    x.Id, x.OccurredUtc, x.ActorName, x.Action, x.Category,
                    x.EntityType, x.EntityName, x.Details, x.DepartmentId, x.DocumentId
                }).ToListAsync();

            return Ok(new { totalRecords = total, page, pageSize, totalPages = (int)Math.Ceiling(total / (double)pageSize), items = rows });
        }

        // Used for actions that happen in the browser (for example printing).
        // The server verifies the caller's enterprise and document access before recording.
        [HttpPost("DocumentAction")]
        public async Task<IActionResult> RecordDocumentAction([FromBody] DocumentAuditInput input)
        {
            var account = await CurrentAccount();
            if (account == null) return Unauthorized();
            if (input == null || input.DocumentId <= 0 ||
                !(input.Action == "Print")) return BadRequest();

            var file = await _db.FileContent.AsNoTracking()
                .Where(x => x.FileContentID == input.DocumentId && x.IsDeleted == 0)
                .Select(x => new { x.FileContentID, x.FileTitle, x.DepartmentId })
                .FirstOrDefaultAsync();
            if (file == null || !file.DepartmentId.HasValue) return NotFound();

            var access = await (from d in _db.Department
                join da in _db.LoginAccountDepartment on d.DepartmenId equals da.DepartmentID
                join ea in _db.LoginAccountEnterPrise on d.EnterpriseId equals ea.EnterPriseID
                where d.DepartmenId == file.DepartmentId.Value && d.Isactive == true
                    && da.LoginAccountID == account.LoginAccountID && da.IsActive == true
                    && ea.LoginAccountID == account.LoginAccountID && ea.IsActive == true
                select d.EnterpriseId).FirstOrDefaultAsync();
            if (access <= 0) return Forbid();

            _db.AuditLogs.Add(new AuditLog {
                EnterpriseId = access, DepartmentId = file.DepartmentId, DocumentId = file.FileContentID,
                ActorLoginAccountId = account.LoginAccountID,
                ActorName = account.DisplayName ?? account.Username,
                Action = "Print", Category = "Document", EntityType = "Document",
                EntityName = file.FileTitle, Details = "Document sent to printer",
                OccurredUtc = DateTime.UtcNow
            });
            await _db.SaveChangesAsync();
            return Ok(new { recorded = true });
        }
    }

    public class DocumentAuditInput
    {
        public long DocumentId { get; set; }
        public string Action { get; set; }
    }
}
