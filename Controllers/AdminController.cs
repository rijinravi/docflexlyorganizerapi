using EnterpriseContentOrganizerAPI.Data;
using EnterpriseContentOrganizerAPI.Models;
using EnterpriseContentOrganizerAPI.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;

namespace EnterpriseContentOrganizerAPI.Controllers
{
    [Authorize]
    [Route("Admin")]
    public class AdminController : Controller
    {
        private readonly DataDbContext _db;
        private readonly IPasswordHasher<LoginAccount> _passwordHasher;

        public AdminController(DataDbContext db, IPasswordHasher<LoginAccount> passwordHasher)
        {
            _db = db;
            _passwordHasher = passwordHasher;
        }

        private async Task<bool> IsAdministrator()
        {
            var username = User.FindFirst(ClaimTypes.Name)?.Value
                ?? User.Identity?.Name;

            if (string.IsNullOrWhiteSpace(username))
                return false;

            return await _db.loginAccount.AnyAsync(x =>
                x.Username == username &&
                x.IsActive == true &&
                x.IsSuperAdmin == true);
        }

        private async Task<IActionResult> RequireAdministrator()
        {
            if (!await IsAdministrator())
                return StatusCode(403, new { message = "Super Admin permission is required." });

            return null;
        }

        private async Task<Dictionary<long, Tuple<long, int>>> GetStorageUsageByEnterpriseIds(System.Collections.Generic.List<long> enterpriseIds)
        {
            var ids = enterpriseIds.Distinct().ToList();
            var usage = ids.ToDictionary(id => id, id => Tuple.Create(0L, 0));
            if (ids.Count == 0) return usage;

            var rows = await (
                from file in _db.FileContent.AsNoTracking()
                join department in _db.Department.AsNoTracking()
                    on file.DepartmentId equals department.DepartmenId
                where ids.Contains(department.EnterpriseId) && file.IsDeleted == 0
                select new { department.EnterpriseId, file.FileSize }
            ).ToListAsync();

            foreach (var row in rows)
            {
                long bytes;
                if (!long.TryParse(row.FileSize, out bytes) || bytes < 0) bytes = 0;
                var current = usage[row.EnterpriseId];
                usage[row.EnterpriseId] = Tuple.Create(
                    current.Item1 > long.MaxValue - bytes ? long.MaxValue : current.Item1 + bytes,
                    current.Item2 + 1);
            }
            return usage;
        }


        // ENTERPRISES
        [HttpGet("Enterprises")]
        public async Task<IActionResult> GetEnterprises()
        {
            var denied = await RequireAdministrator();
            if (denied != null) return denied;

            var items = await _db.EnterPrise
                .OrderBy(x => x.EnterpriseName)
                .Select(x => new {
                    x.EnterPriseID, x.EnterpriseName, x.EnterpriseKey,
                    x.PrimaryAddressLine1, x.PrimaryAddressLine2, x.PrimaryCity,
                    x.PrimaryState, x.PrimaryZip, x.BillingAddressLine1,
                    x.BillingAddressLine2, x.BillingCity, x.BillingState,
                    x.BillingZip, x.HomePhone, x.CellPhone, x.OfficePhone,
                    x.FaxNumber, x.EmailAddress, x.IsActive, x.CreatedDate
                }).ToListAsync();

            var usage = await GetStorageUsageByEnterpriseIds(items.Select(x => x.EnterPriseID).ToList());
            return Ok(items.Select(x => new {
                x.EnterPriseID, x.EnterpriseName, x.EnterpriseKey,
                x.PrimaryAddressLine1, x.PrimaryAddressLine2, x.PrimaryCity,
                x.PrimaryState, x.PrimaryZip, x.BillingAddressLine1,
                x.BillingAddressLine2, x.BillingCity, x.BillingState,
                x.BillingZip, x.HomePhone, x.CellPhone, x.OfficePhone,
                x.FaxNumber, x.EmailAddress, x.IsActive, x.CreatedDate,
                TotalStorageBytes = usage[x.EnterPriseID].Item1,
                TotalStorageMB = Math.Round((decimal)usage[x.EnterPriseID].Item1 / (1024m * 1024m), 2),
                DocumentCount = usage[x.EnterPriseID].Item2
            }));
        }

        [HttpPost("Enterprises")]
        public async Task<IActionResult> CreateEnterprise([FromBody] EnterPrise model)
        {
            var denied = await RequireAdministrator();
            if (denied != null) return denied;
            if (model == null || string.IsNullOrWhiteSpace(model.EnterpriseName))
                return BadRequest(new { message = "Enterprise name is required." });

            model.EnterPriseID = 0;
            model.EnterpriseName = model.EnterpriseName.Trim();
            model.EmailAddress = string.IsNullOrWhiteSpace(model.EmailAddress) ? null : model.EmailAddress.Trim();
            if (!string.IsNullOrWhiteSpace(model.EmailAddress) &&
                await _db.EnterPrise.AnyAsync(x => x.EmailAddress != null &&
                    x.EmailAddress.Trim().ToLower() == model.EmailAddress.ToLower() &&
                    x.EnterpriseName.Trim().ToLower() == model.EnterpriseName.ToLower()))
                return Conflict(new { code = "DUPLICATE_ENTERPRISE_NAME", message = "An enterprise with this name already exists for this customer." });
            model.EnterpriseKey = model.EnterpriseKey ?? Guid.NewGuid();
            model.IsActive = 1;
            model.CreatedDate = DateTimeOffset.UtcNow;

            _db.EnterPrise.Add(model);
            await _db.SaveChangesAsync();
            return Ok(model);
        }

        [HttpPut("Enterprises/{id:long}")]
        public async Task<IActionResult> UpdateEnterprise(long id, [FromBody] EnterPrise model)
        {
            var denied = await RequireAdministrator();
            if (denied != null) return denied;
            if (model == null || string.IsNullOrWhiteSpace(model.EnterpriseName))
                return BadRequest(new { message = "Enterprise name is required." });

            var entity = await _db.EnterPrise.FirstOrDefaultAsync(x => x.EnterPriseID == id);
            if (entity == null) return NotFound();

            var normalizedName = model.EnterpriseName.Trim().ToLower();
            var ownerEmail = string.IsNullOrWhiteSpace(model.EmailAddress) ? entity.EmailAddress : model.EmailAddress.Trim();
            if (!string.IsNullOrWhiteSpace(ownerEmail) &&
                await _db.EnterPrise.AnyAsync(x => x.EnterPriseID != id &&
                    x.EmailAddress != null &&
                    x.EmailAddress.Trim().ToLower() == ownerEmail.ToLower() &&
                    x.EnterpriseName.Trim().ToLower() == normalizedName))
                return Conflict(new { code = "DUPLICATE_ENTERPRISE_NAME", message = "An enterprise with this name already exists for this customer." });

            entity.EnterpriseName = model.EnterpriseName.Trim();
            entity.PrimaryAddressLine1 = model.PrimaryAddressLine1;
            entity.PrimaryAddressLine2 = model.PrimaryAddressLine2;
            entity.PrimaryCity = model.PrimaryCity;
            entity.PrimaryState = model.PrimaryState;
            entity.PrimaryZip = model.PrimaryZip;
            entity.BillingAddressLine1 = model.BillingAddressLine1;
            entity.BillingAddressLine2 = model.BillingAddressLine2;
            entity.BillingCity = model.BillingCity;
            entity.BillingState = model.BillingState;
            entity.BillingZip = model.BillingZip;
            entity.HomePhone = model.HomePhone;
            entity.CellPhone = model.CellPhone;
            entity.OfficePhone = model.OfficePhone;
            entity.FaxNumber = model.FaxNumber;
            entity.EmailAddress = model.EmailAddress;
            await _db.SaveChangesAsync();
            return Ok(entity);
        }

        // DEPARTMENTS
        [HttpGet("Departments")]
        public async Task<IActionResult> GetDepartments([FromQuery] long? enterpriseId)
        {
            var denied = await RequireAdministrator();
            if (denied != null) return denied;

            var query = _db.Department.AsQueryable();
            if (enterpriseId.HasValue)
                query = query.Where(x => x.EnterpriseId == enterpriseId.Value);

            var items = await query
                .OrderBy(x => x.DepartmentName)
                .Select(x => new {
                    x.DepartmenId, x.EnterpriseId, x.DepartmentName,
                    x.DepartmentColor, x.Isactive, x.CreatedDate
                }).ToListAsync();

            var departmentIds = items.Select(x => x.DepartmenId).ToList();
            var fileRows = await _db.FileContent.AsNoTracking()
                .Where(f => f.IsDeleted == 0 && f.DepartmentId.HasValue && departmentIds.Contains(f.DepartmentId.Value))
                .Select(f => new { DepartmentId = f.DepartmentId.Value, f.FileSize })
                .ToListAsync();
            var deptUsage = departmentIds.ToDictionary(id => id, id => Tuple.Create(0L, 0));
            foreach (var row in fileRows)
            {
                long bytes;
                if (!long.TryParse(row.FileSize, out bytes) || bytes < 0) bytes = 0;
                var current = deptUsage[row.DepartmentId];
                deptUsage[row.DepartmentId] = Tuple.Create(current.Item1 + bytes, current.Item2 + 1);
            }

            return Ok(items.Select(x => new {
                x.DepartmenId, x.EnterpriseId, x.DepartmentName,
                x.DepartmentColor, x.Isactive, x.CreatedDate,
                TotalStorageBytes = deptUsage[x.DepartmenId].Item1,
                TotalStorageMB = Math.Round((decimal)deptUsage[x.DepartmenId].Item1 / (1024m * 1024m), 2),
                DocumentCount = deptUsage[x.DepartmenId].Item2
            }));
        }

        [HttpPost("Departments")]
        public async Task<IActionResult> CreateDepartment([FromBody] Department model)
        {
            var denied = await RequireAdministrator();
            if (denied != null) return denied;
            if (model == null || string.IsNullOrWhiteSpace(model.DepartmentName))
                return BadRequest(new { message = "Department name is required." });

            var enterpriseExists = await _db.EnterPrise.AnyAsync(x =>
                x.EnterPriseID == model.EnterpriseId && x.IsActive == 1);
            if (!enterpriseExists)
                return BadRequest(new { message = "The selected enterprise does not exist or is inactive." });

            model.DepartmenId = 0;
            model.DepartmentName = model.DepartmentName.Trim();
            model.Isactive = true;
            model.CreatedDate = DateTimeOffset.UtcNow;
            _db.Department.Add(model);
            await _db.SaveChangesAsync();
            return Ok(model);
        }

        [HttpPut("Departments/{id:long}")]
        public async Task<IActionResult> UpdateDepartment(long id, [FromBody] Department model)
        {
            var denied = await RequireAdministrator();
            if (denied != null) return denied;
            if (model == null || string.IsNullOrWhiteSpace(model.DepartmentName))
                return BadRequest(new { message = "Department name is required." });

            var entity = await _db.Department.FirstOrDefaultAsync(x => x.DepartmenId == id);
            if (entity == null) return NotFound();

            var enterpriseExists = await _db.EnterPrise.AnyAsync(x =>
                x.EnterPriseID == model.EnterpriseId && x.IsActive == 1);
            if (!enterpriseExists)
                return BadRequest(new { message = "The selected enterprise does not exist or is inactive." });

            entity.EnterpriseId = model.EnterpriseId;
            entity.DepartmentName = model.DepartmentName.Trim();
            entity.DepartmentColor = model.DepartmentColor;
            entity.Isactive = model.Isactive;
            await _db.SaveChangesAsync();
            return Ok(entity);
        }

        // USERS (never return Password)
        [HttpGet("Users")]
        public async Task<IActionResult> GetUsers()
        {
            var denied = await RequireAdministrator();
            if (denied != null) return denied;

            var users = await _db.loginAccount
                .Where(x => x.IsActive == true)
                .OrderBy(x => x.Username)
                .Select(x => new {
                    x.LoginAccountID,
                    // Convert text-like database columns explicitly in SQL. This also
                    // tolerates legacy databases where one of these columns was created
                    // with a numeric SQL type, avoiding SqlDataReader.GetString casts.
                    Username = Convert.ToString(x.Username),
                    EmailAddress = Convert.ToString(x.EmailAddress),
                    x.IsActive,
                    x.IsSpecialUser,
                    x.IsSuperAdmin,
                    MobileNumber = Convert.ToString(x.MobileNumber),
                    x.CreatedDate
                }).ToListAsync();
            return Ok(users);
        }

        // One-time migration for the legacy API, which stored passwords as plaintext.
        // Safe to run more than once: ASP.NET Core Identity v3 hashes begin with AQAAAA.
        [HttpPost("Users/MigrateLegacyPasswords")]
        public async Task<IActionResult> MigrateLegacyPasswords()
        {
            var denied = await RequireAdministrator();
            if (denied != null) return denied;

            var accounts = await _db.loginAccount.ToListAsync();
            var migrated = 0;
            foreach (var account in accounts)
            {
                if (string.IsNullOrWhiteSpace(account.Password) ||
                    account.Password.StartsWith("AQAAAA", StringComparison.Ordinal))
                    continue;

                account.Password = _passwordHasher.HashPassword(account, account.Password);
                migrated++;
            }

            if (migrated > 0) await _db.SaveChangesAsync();
            return Ok(new { message = "Legacy password migration completed.", migratedCount = migrated });
        }

        // Create an account and link it to the selected enterprise in one database save.
        [HttpPost("Users/CreateAndLink")]
        public async Task<IActionResult> CreateAndLinkEnterpriseUser([FromBody] CreateEnterpriseUserRequest model)
        {
            var denied = await RequireAdministrator();
            if (denied != null) return denied;

            if (model == null || string.IsNullOrWhiteSpace(model.Username) ||
                string.IsNullOrWhiteSpace(model.EmailAddress) || string.IsNullOrWhiteSpace(model.Password))
                return BadRequest(new { message = "Username, email address and password are required." });
            if (!PasswordPolicy.IsValid(model.Password))
                return BadRequest(new { message = PasswordPolicy.RequirementMessage });
            if (!string.Equals(model.Password, model.ConfirmPassword, StringComparison.Ordinal))
                return BadRequest(new { message = "Password and confirm password do not match." });
            if (model.EnterpriseID <= 0 || !await _db.EnterPrise.AnyAsync(x => x.EnterPriseID == model.EnterpriseID && x.IsActive == 1))
                return BadRequest(new { message = "A valid active enterprise is required." });

            var username = model.Username.Trim();
            var email = model.EmailAddress.Trim();
            var duplicate = await _db.loginAccount.AnyAsync(x => x.Username == username || x.EmailAddress == email);
            if (duplicate)
                return Conflict(new { message = "A login account with this username or email already exists." });

            var account = new LoginAccount
            {
                Username = username,
                EmailAddress = email,
                MobileNumber = string.IsNullOrWhiteSpace(model.MobileNumber) ? null : model.MobileNumber.Trim(),
                IsActive = true,
                IsSpecialUser = model.IsSpecialUser,
                CreatedDate = DateTimeOffset.UtcNow
            };
            account.Password = _passwordHasher.HashPassword(account, model.Password);

            using (var transaction = await _db.Database.BeginTransactionAsync())
            {
                _db.loginAccount.Add(account);
                await _db.SaveChangesAsync();

                _db.LoginAccountEnterPrise.Add(new LoginAccountEnterPrise
                {
                    LoginAccountID = account.LoginAccountID,
                    EnterPriseID = model.EnterpriseID,
                    IsActive = true
                });
                await _db.SaveChangesAsync();
                transaction.Commit();
            }
            return Ok(new
            {
                account.LoginAccountID,
                account.Username,
                account.EmailAddress,
                account.MobileNumber,
                account.IsActive,
                account.IsSpecialUser,
                account.CreatedDate
            });
        }

        [HttpGet("EnterpriseUsers/{enterpriseId:long}")]
        public async Task<IActionResult> GetEnterpriseUsers(long enterpriseId)
        {
            var denied = await RequireAdministrator();
            if (denied != null) return denied;

            var users = await (
                from assignment in _db.LoginAccountEnterPrise
                join user in _db.loginAccount on assignment.LoginAccountID equals user.LoginAccountID
                where assignment.EnterPriseID == enterpriseId
                select new {
                    user.LoginAccountID,
                    Username = Convert.ToString(user.Username),
                    EmailAddress = Convert.ToString(user.EmailAddress),
                    user.IsActive,
                    user.IsSpecialUser,
                    user.IsSuperAdmin,
                    MobileNumber = Convert.ToString(user.MobileNumber),
                    AssignmentIsActive = assignment.IsActive
                }).OrderBy(x => x.Username).ToListAsync();
            return Ok(users);
        }

        [HttpPost("EnterpriseUsers")]
        public async Task<IActionResult> LinkEnterpriseUser([FromBody] UserEnterpriseAssignment model)
        {
            var denied = await RequireAdministrator();
            if (denied != null) return denied;
            if (model == null || model.LoginAccountID <= 0 || model.EnterpriseID <= 0)
                return BadRequest(new { message = "User and enterprise are required." });

            var valid = await _db.loginAccount.AnyAsync(x => x.LoginAccountID == model.LoginAccountID && x.IsActive == true)
                && await _db.EnterPrise.AnyAsync(x => x.EnterPriseID == model.EnterpriseID && x.IsActive == 1);
            if (!valid) return BadRequest(new { message = "Active user and enterprise are required." });

            var assignment = await _db.LoginAccountEnterPrise.FirstOrDefaultAsync(x =>
                x.LoginAccountID == model.LoginAccountID && x.EnterPriseID == model.EnterpriseID);
            if (assignment == null)
            {
                assignment = new LoginAccountEnterPrise {
                    LoginAccountID = model.LoginAccountID,
                    EnterPriseID = model.EnterpriseID,
                    IsActive = true
                };
                _db.LoginAccountEnterPrise.Add(assignment);
            }
            else assignment.IsActive = true;

            await _db.SaveChangesAsync();
            return Ok(new { message = "User linked to enterprise.", assignment.LoginAccountEnterPriseID });
        }

        [HttpDelete("EnterpriseUsers/{enterpriseId:long}/{userId:long}")]
        public async Task<IActionResult> UnlinkEnterpriseUser(long enterpriseId, long userId)
        {
            var denied = await RequireAdministrator();
            if (denied != null) return denied;

            var assignment = await _db.LoginAccountEnterPrise.FirstOrDefaultAsync(x =>
                x.EnterPriseID == enterpriseId && x.LoginAccountID == userId);
            if (assignment == null) return NotFound();

            assignment.IsActive = false;

            var departmentIds = _db.Department
                .Where(d => d.EnterpriseId == enterpriseId)
                .Select(d => d.DepartmenId);
            var departmentAssignments = await _db.LoginAccountDepartment
                .Where(x => x.LoginAccountID == userId && departmentIds.Contains(x.DepartmentID))
                .ToListAsync();
            foreach (var item in departmentAssignments) item.IsActive = false;

            await _db.SaveChangesAsync();
            return Ok(new { message = "User unlinked from enterprise and its departments." });
        }

        // DEPARTMENT USER ASSIGNMENTS
        [HttpGet("DepartmentUsers/{departmentId:long}")]
        public async Task<IActionResult> GetDepartmentUsers(long departmentId)
        {
            var denied = await RequireAdministrator();
            if (denied != null) return denied;

            var users = await (
                from assignment in _db.LoginAccountDepartment
                join user in _db.loginAccount on assignment.LoginAccountID equals user.LoginAccountID
                where assignment.DepartmentID == departmentId
                select new {
                    user.LoginAccountID,
                    Username = Convert.ToString(user.Username),
                    EmailAddress = Convert.ToString(user.EmailAddress),
                    user.IsActive,
                    user.IsSpecialUser,
                    user.IsSuperAdmin,
                    MobileNumber = Convert.ToString(user.MobileNumber),
                    AssignmentIsActive = assignment.IsActive
                }).OrderBy(x => x.Username).ToListAsync();
            return Ok(users);
        }

        [HttpPost("DepartmentUsers")]
        public async Task<IActionResult> LinkDepartmentUser([FromBody] UserDepartmentAssignment model)
        {
            var denied = await RequireAdministrator();
            if (denied != null) return denied;
            if (model == null || model.LoginAccountID <= 0 || model.DepartmentID <= 0)
                return BadRequest(new { message = "User and department are required." });

            var department = await _db.Department.FirstOrDefaultAsync(x =>
                x.DepartmenId == model.DepartmentID && x.Isactive == true);
            var userExists = await _db.loginAccount.AnyAsync(x =>
                x.LoginAccountID == model.LoginAccountID && x.IsActive == true);
            if (department == null || !userExists)
                return BadRequest(new { message = "Active user and department are required." });

            var enterprise = await _db.EnterPrise.FirstOrDefaultAsync(x =>
                x.EnterPriseID == department.EnterpriseId && x.IsActive == 1);
            if (enterprise == null)
                return BadRequest(new { message = "The department's enterprise is inactive." });

            // A department assignment always implies enterprise membership.
            var enterpriseAssignment = await _db.LoginAccountEnterPrise.FirstOrDefaultAsync(x =>
                x.LoginAccountID == model.LoginAccountID && x.EnterPriseID == department.EnterpriseId);
            if (enterpriseAssignment == null)
            {
                _db.LoginAccountEnterPrise.Add(new LoginAccountEnterPrise {
                    LoginAccountID = model.LoginAccountID,
                    EnterPriseID = department.EnterpriseId,
                    IsActive = true
                });
            }
            else enterpriseAssignment.IsActive = true;

            var assignment = await _db.LoginAccountDepartment.FirstOrDefaultAsync(x =>
                x.LoginAccountID == model.LoginAccountID && x.DepartmentID == model.DepartmentID);
            if (assignment == null)
            {
                assignment = new LoginAccountDepartment {
                    LoginAccountID = model.LoginAccountID,
                    DepartmentID = model.DepartmentID,
                    IsActive = true
                };
                _db.LoginAccountDepartment.Add(assignment);
            }
            else assignment.IsActive = true;

            await _db.SaveChangesAsync();
            return Ok(new { message = "User linked to department and enterprise." });
        }

        [HttpDelete("DepartmentUsers/{departmentId:long}/{userId:long}")]
        public async Task<IActionResult> UnlinkDepartmentUser(long departmentId, long userId)
        {
            var denied = await RequireAdministrator();
            if (denied != null) return denied;

            var assignment = await _db.LoginAccountDepartment.FirstOrDefaultAsync(x =>
                x.DepartmentID == departmentId && x.LoginAccountID == userId);
            if (assignment == null) return NotFound();

            assignment.IsActive = false;
            await _db.SaveChangesAsync();
            return Ok(new { message = "User unlinked from department." });
        }
    }

    public class CreateEnterpriseUserRequest
    {
        public long EnterpriseID { get; set; }
        public string Username { get; set; }
        public string EmailAddress { get; set; }
        public string Password { get; set; }
        public string ConfirmPassword { get; set; }
        public string MobileNumber { get; set; }
        public bool IsSpecialUser { get; set; }
    }

    public class UserEnterpriseAssignment
    {
        public long LoginAccountID { get; set; }
        public long EnterpriseID { get; set; }
    }

    public class UserDepartmentAssignment
    {
        public long LoginAccountID { get; set; }
        public long DepartmentID { get; set; }
    }
}
