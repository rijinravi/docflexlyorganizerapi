using EnterpriseContentOrganizerAPI.Data;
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
    [Route("Admin/SearchAnalytics")]
    public class SearchAnalyticsController : ControllerBase
    {
        private readonly DataDbContext _db;

        public SearchAnalyticsController(DataDbContext db)
        {
            _db = db;
        }

        private async Task<EnterpriseContentOrganizerAPI.Models.LoginAccount> GetCurrentAccount()
        {
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity?.Name;
            if (string.IsNullOrWhiteSpace(username)) return null;

            return await _db.loginAccount.FirstOrDefaultAsync(x =>
                x.Username == username && x.IsActive == true);
        }

        [HttpPost("Record")]
        public async Task<IActionResult> Record([FromBody] RecordDocumentSearchRequest request)
        {
            if (request == null || request.FileID <= 0 || string.IsNullOrWhiteSpace(request.SearchTerm))
                return BadRequest(new { message = "File and search term are required." });

            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity?.Name;
            if (string.IsNullOrWhiteSpace(username)) return Unauthorized();

            var userId = await _db.loginAccount
                .Where(x => x.Username == username && x.IsActive == true)
                .Select(x => (long?)x.LoginAccountID)
                .FirstOrDefaultAsync();
            if (!userId.HasValue) return Unauthorized();

            var fileScope = await (
                from file in _db.FileContent
                join department in _db.Department on file.DepartmentId equals (long?)department.DepartmenId
                join enterprise in _db.EnterPrise on department.EnterpriseId equals enterprise.EnterPriseID
                join departmentAssignment in _db.LoginAccountDepartment on department.DepartmenId equals departmentAssignment.DepartmentID
                join enterpriseAssignment in _db.LoginAccountEnterPrise on enterprise.EnterPriseID equals enterpriseAssignment.EnterPriseID
                where file.FileContentID == request.FileID
                    && file.IsDeleted == 0
                    && department.Isactive == true
                    && enterprise.IsActive == 1
                    && departmentAssignment.LoginAccountID == userId.Value
                    && departmentAssignment.IsActive == true
                    && enterpriseAssignment.LoginAccountID == userId.Value
                    && enterpriseAssignment.IsActive == true
                select new { DepartmentID = department.DepartmenId, EnterpriseID = enterprise.EnterPriseID }
            ).FirstOrDefaultAsync();

            if (fileScope == null) return Forbid();

            _db.DocumentSearchHistory.Add(new EnterpriseContentOrganizerAPI.Models.DocumentSearchHistory
            {
                EnterpriseID = fileScope.EnterpriseID,
                DepartmentID = fileScope.DepartmentID,
                UserID = userId.Value,
                SearchTerm = request.SearchTerm.Trim().Substring(0, Math.Min(request.SearchTerm.Trim().Length, 500)),
                SearchType = string.Equals(request.SearchType, "Excel", StringComparison.OrdinalIgnoreCase) ? "Excel" : "PDF",
                ResultCount = Math.Max(0, request.ResultCount),
                IsSuccessful = request.ResultCount > 0,
                SearchDate = DateTime.UtcNow
            });
            await _db.SaveChangesAsync();
            return Ok(new { Recorded = true });
        }

        [HttpGet]
        public async Task<IActionResult> Get([FromQuery] long enterpriseId, [FromQuery] int days = 30)
        {
            var account = await GetCurrentAccount();
            if (account == null) return Unauthorized();

            // Special users may view analytics only for an enterprise they belong to.
            // Product Super Admins retain their platform-wide administrative access.
            if (account.IsSuperAdmin != true && account.IsSpecialUser != true)
                return Forbid();

            if (enterpriseId <= 0)
                return BadRequest(new { message = "A valid enterpriseId is required." });

            if (account.IsSuperAdmin != true)
            {
                var isLinked = await _db.LoginAccountEnterPrise.AnyAsync(x =>
                    x.LoginAccountID == account.LoginAccountID &&
                    x.EnterPriseID == enterpriseId &&
                    x.IsActive == true);
                if (!isLinked) return Forbid();
            }

            days = days == 7 || days == 30 || days == 90 ? days : 30;
            var fromDate = DateTime.UtcNow.Date.AddDays(-days + 1);
            var toDate = DateTime.UtcNow;

            var enterprise = await _db.EnterPrise
                .Where(x => x.EnterPriseID == enterpriseId)
                .Select(x => new { x.EnterPriseID, x.EnterpriseName })
                .FirstOrDefaultAsync();

            if (enterprise == null) return NotFound(new { message = "Enterprise not found." });

            var query = _db.DocumentSearchHistory
                .Where(x => x.EnterpriseID == enterpriseId && x.SearchDate >= fromDate && x.SearchDate <= toDate);

            var totalSearches = await query.CountAsync();
            var successfulSearches = await query.CountAsync(x => x.IsSuccessful);
            var noResultSearches = totalSearches - successfulSearches;
            var activeSearchUsers = await query.Where(x => x.UserID.HasValue)
                .Select(x => x.UserID.Value).Distinct().CountAsync();

            // Use conditional SUM instead of Count(predicate). Older EF Core
            // versions often cannot translate Count(predicate) inside GroupBy.
            var dailyTrend = await query
                .GroupBy(x => x.SearchDate.Date)
                .Select(g => new
                {
                    Date = g.Key,
                    Total = g.Count(),
                    Successful = g.Sum(x => x.IsSuccessful ? 1 : 0)
                })
                .OrderBy(x => x.Date)
                .ToListAsync();

            // Use SUM for conditional aggregation for compatibility with older EF Core versions.
            var popularTerms = await query
                .Where(x => x.SearchTerm != null && x.SearchTerm != "")
                .GroupBy(x => x.SearchTerm)
                .Select(g => new
                {
                    SearchTerm = g.Key,
                    SearchCount = g.Count(),
                    SuccessfulCount = g.Sum(x => x.IsSuccessful ? 1 : 0)
                })
                .OrderByDescending(x => x.SearchCount)
                .Take(10)
                .ToListAsync();

            var noResultTerms = await query
                .Where(x => !x.IsSuccessful && x.SearchTerm != null && x.SearchTerm != "")
                .GroupBy(x => x.SearchTerm)
                .Select(g => new { SearchTerm = g.Key, SearchCount = g.Count() })
                .OrderByDescending(x => x.SearchCount)
                .Take(10)
                .ToListAsync();

            var searchTypes = await query
                .GroupBy(x => x.SearchType)
                .Select(g => new { SearchType = g.Key, SearchCount = g.Count() })
                .OrderByDescending(x => x.SearchCount)
                .ToListAsync();

            // Aggregate search history first, without a LEFT JOIN inside GroupBy.
            // This shape is compatible with older EF Core query translators.
            var departmentCounts = await query
                .GroupBy(x => x.DepartmentID)
                .Select(g => new
                {
                    DepartmentID = g.Key,
                    SearchCount = g.Count()
                })
                .OrderByDescending(x => x.SearchCount)
                .Take(10)
                .ToListAsync();

            var departmentIds = departmentCounts
                .Where(x => x.DepartmentID.HasValue)
                .Select(x => x.DepartmentID.Value)
                .Distinct()
                .ToList();

            var departmentNames = await _db.Department
                .Where(d => departmentIds.Contains(d.DepartmenId))
                .Select(d => new { d.DepartmenId, d.DepartmentName })
                .ToDictionaryAsync(d => d.DepartmenId, d => d.DepartmentName);

            var departmentUsage = departmentCounts
                .Select(x => new
                {
                    DepartmentID = x.DepartmentID,
                    DepartmentName = x.DepartmentID.HasValue &&
                                     departmentNames.ContainsKey(x.DepartmentID.Value)
                        ? departmentNames[x.DepartmentID.Value]
                        : "All departments",
                    SearchCount = x.SearchCount
                })
                .ToList();

            return Ok(new
            {
                EnterpriseID = enterprise.EnterPriseID,
                EnterpriseName = enterprise.EnterpriseName,
                FromDate = fromDate,
                ToDate = toDate,
                Days = days,
                TotalSearches = totalSearches,
                SuccessfulSearches = successfulSearches,
                NoResultSearches = noResultSearches,
                ActiveSearchUsers = activeSearchUsers,
                SuccessRate = totalSearches == 0 ? 0 : Math.Round((double)successfulSearches * 100.0 / totalSearches, 1),
                DailyTrend = dailyTrend,
                PopularTerms = popularTerms,
                NoResultTerms = noResultTerms,
                SearchTypes = searchTypes,
                DepartmentUsage = departmentUsage
            });
        }
    }

    public class RecordDocumentSearchRequest
    {
        public long FileID { get; set; }
        public string SearchTerm { get; set; }
        public string SearchType { get; set; }
        public int ResultCount { get; set; }
    }
}
