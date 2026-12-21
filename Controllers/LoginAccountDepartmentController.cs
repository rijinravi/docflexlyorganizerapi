using EnterpriseContentOrganizerAPI.Data;
using EnterpriseContentOrganizerAPI.Models;
using EnterpriseContentOrganizerAPI.Service;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using System;
using System.Threading.Tasks;
using System.Security.Claims;
using System.Linq;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseContentOrganizerAPI.Controllers
{
    public class LoginAccountDepartmentController : Controller
    {
        private readonly ILoginAccountDepartmentService _loginAccountDepartmentService;
        private readonly DataDbContext _DbContext;
        private readonly IConfiguration _configuration;


        public LoginAccountDepartmentController(IConfiguration configuration, ILoginAccountDepartmentService loginAccountDepartmentService, DataDbContext DbContext)
        {
            _configuration = configuration;
            _loginAccountDepartmentService = loginAccountDepartmentService;
            _DbContext = DbContext;
        }


        private async Task<bool> IsSuperAdmin()
        {
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity?.Name;
            return !string.IsNullOrWhiteSpace(username) && await _DbContext.loginAccount.AnyAsync(x =>
                x.Username == username && x.IsActive == true && x.IsSuperAdmin == true);
        }


        private async Task<long?> GetCurrentUserId()
        {
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity?.Name;
            if (string.IsNullOrWhiteSpace(username)) return null;
            return await _DbContext.loginAccount.Where(x => x.Username == username && x.IsActive == true)
                .Select(x => (long?)x.LoginAccountID).FirstOrDefaultAsync();
        }

        // Customer-side department administration is restricted to departments
        // belonging to an enterprise to which the caller is actively linked.
        private async Task<bool> CanManageDepartment(long departmentId, long targetUserId)
        {
            var callerId = await GetCurrentUserId();
            if (!callerId.HasValue) return false;
            if (await IsSuperAdmin()) return true;

            var enterpriseId = await _DbContext.Department
                .Where(d => d.DepartmenId == departmentId && d.Isactive == true)
                .Select(d => (long?)d.EnterpriseId).FirstOrDefaultAsync();
            if (!enterpriseId.HasValue) return false;

            var caller = await _DbContext.loginAccount.FirstOrDefaultAsync(x =>
                x.LoginAccountID == callerId.Value && x.IsActive == true);
            if (caller == null) return false;

            var callerLinked = await _DbContext.LoginAccountEnterPrise.AnyAsync(a =>
                a.LoginAccountID == callerId.Value && a.EnterPriseID == enterpriseId.Value && a.IsActive == true);
            var targetLinked = await _DbContext.LoginAccountEnterPrise.AnyAsync(a =>
                a.LoginAccountID == targetUserId && a.EnterPriseID == enterpriseId.Value && a.IsActive == true);
            if (!callerLinked || !targetLinked) return false;

            // Enterprise membership alone must not grant the ability to change
            // another user's department access. Only the primary subscriber may do so.
            var subscription = await _DbContext.CustomerSubscriptions.AsNoTracking()
                .Where(x => x.EnterpriseId == enterpriseId.Value &&
                    (x.Status == "Active" || x.Status == "GracePeriod" || x.Status == "Expired"))
                .OrderByDescending(x => x.PeriodEndUtc)
                .ThenByDescending(x => x.Id)
                .FirstOrDefaultAsync();
            if (subscription == null || string.IsNullOrWhiteSpace(subscription.Email)) return false;

            var ownerEmail = subscription.Email.Trim();
            var callerEmail = (caller.EmailAddress ?? caller.Username ?? string.Empty).Trim();
            return string.Equals(ownerEmail, callerEmail, StringComparison.OrdinalIgnoreCase)
                || string.Equals(ownerEmail, (caller.Username ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);
        }

        [Authorize]
        [HttpPut]
        [Route("Loginaccount/DeactivateLoginAccountDepartment/{assignmentId:long}")]
        public async Task<IActionResult> DeactivateLoginAccountDepartment(long assignmentId)
        {
            var assignment = await _DbContext.LoginAccountDepartment
                .FirstOrDefaultAsync(x => x.LoginAccountDepartmentID == assignmentId && x.IsActive == true);
            if (assignment == null) return NotFound();
            if (!await CanManageDepartment(assignment.DepartmentID, assignment.LoginAccountID)) return Forbid();
            assignment.IsActive = false;
            await _DbContext.SaveChangesAsync();
            return Ok(new { message = "Department access removed." });
        }

        [Authorize]
        [HttpGet]
        [Route("Loginaccount/GetLoginAccountDepartmentData/{loginAccountId}")]
        public async Task<IActionResult> GetLoginAccountDepartmentData(long loginAccountId)
        {
            try
            {
                var username = User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity?.Name;
                var currentUser = await _DbContext.loginAccount.FirstOrDefaultAsync(x => x.Username == username && x.IsActive == true);
                if (currentUser == null) return Unauthorized();
                if (loginAccountId != currentUser.LoginAccountID && !await IsSuperAdmin()) return Forbid();
                var login = await _loginAccountDepartmentService.GetLoginAccountDepartmentData(loginAccountId);
                return Ok(login);
            }
            catch (Exception ex)
            {

                throw new ApplicationException("Error occured while retrieving GetLoginAccountDepartmentData() Information." + ex.ToString());
            }
        }

        [Authorize]
        [HttpGet]
        [Route("Loginaccount/GetLoginAccountDepartmentDataList")]
        public async Task<IActionResult> GetLoginAccountDepartmentDataList()
        {
            try
            {
                if (!await IsSuperAdmin()) return Forbid();
                var login = await _loginAccountDepartmentService.GetLoginAccountDepartmentDataList();
                return Ok(login);
            }
            catch (Exception ex)
            {

                throw new ApplicationException("Error occured while retrieving GetLoginAccountDepartmentDataList() list Information." + ex.ToString());
            }
        }


        [Authorize]
        [HttpPost]
        [Route("Loginaccount/CreateLoginAccountDepartment")]
        public async Task<IActionResult> CreateLoginAccountDepartment([FromBody] LoginAccountDepartment model)
        {
            try
            {
                if (model == null || model.LoginAccountID <= 0 || model.DepartmentID <= 0)
                    return BadRequest("Assignment details are required.");
                if (!await CanManageDepartment(model.DepartmentID, model.LoginAccountID)) return Forbid();

                var existing = await _DbContext.LoginAccountDepartment.FirstOrDefaultAsync(x =>
                    x.LoginAccountID == model.LoginAccountID && x.DepartmentID == model.DepartmentID);
                if (existing != null)
                {
                    if (existing.IsActive == true) return Ok(existing);
                    existing.IsActive = true;
                    await _DbContext.SaveChangesAsync();
                    return Ok(existing);
                }

                model.LoginAccountDepartmentID = 0;
                model.IsActive = true;
                _DbContext.LoginAccountDepartment.Add(model);
                await _DbContext.SaveChangesAsync();
                return Ok(model);
            }
            catch (Exception ex)
            {

                throw new ApplicationException("Error occured while creating Login Account User." + ex.ToString());
            }
        }

    }

}
