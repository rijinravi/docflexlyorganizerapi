using EnterpriseContentOrganizerAPI.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Data.SqlClient;
using EnterpriseContentOrganizerAPI.Models;

namespace EnterpriseContentOrganizerAPI.Controllers
{
    [Authorize]
    [Route("CustomerDepartmentManagement")]
    public class CustomerDepartmentManagementController : Controller
    {
        private readonly DataDbContext _db;
        public CustomerDepartmentManagementController(DataDbContext db) { _db = db; }

        private async Task<LoginAccount> GetCustomerUser()
        {
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity?.Name;
            if (string.IsNullOrWhiteSpace(username)) return null;
            return await _db.loginAccount.FirstOrDefaultAsync(x => x.Username == username && x.IsActive == true && x.IsSuperAdmin != true);
        }

        private async Task<bool> IsLinkedToEnterprise(long userId, long enterpriseId)
        {
            return await _db.LoginAccountEnterPrise.AnyAsync(x => x.LoginAccountID == userId && x.EnterPriseID == enterpriseId && x.IsActive == true)
                && await _db.EnterPrise.AnyAsync(x => x.EnterPriseID == enterpriseId && x.IsActive == 1);
        }

        // Only the primary subscriber may delete a department. Being linked to an
        // enterprise is not sufficient because invited team members are also linked.
        private async Task<bool> IsPrimarySubscriberForEnterprise(LoginAccount account, long enterpriseId)
        {
            if (account == null) return false;
            var subscription = await _db.CustomerSubscriptions.AsNoTracking()
                .Where(x => x.EnterpriseId == enterpriseId
                    && (x.Status == "Active" || x.Status == "GracePeriod" || x.Status == "Expired"))
                .OrderByDescending(x => x.PeriodEndUtc)
                .ThenByDescending(x => x.Id)
                .FirstOrDefaultAsync();

            if (subscription == null || string.IsNullOrWhiteSpace(subscription.Email))
                return false;

            var ownerEmail = subscription.Email.Trim();
            var accountEmail = (account.EmailAddress ?? account.Username ?? string.Empty).Trim();
            return string.Equals(ownerEmail, accountEmail, StringComparison.OrdinalIgnoreCase)
                || string.Equals(ownerEmail, (account.Username ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);
        }

        public class DeleteDepartmentInput
        {
            public long? TargetDepartmentId { get; set; }
        }

        public class CreateDepartmentInput
        {
            public long EnterpriseId { get; set; }
            public string DepartmentName { get; set; }
            public string DepartmentColor { get; set; }
        }


        [HttpPost("Departments")]
        public async Task<IActionResult> CreateCustomerDepartment(
            [FromBody] CreateDepartmentInput input)
        {
            var account = await GetCustomerUser();

            if (account == null)
                return StatusCode(403, new
                {
                    message = "Customer account permission is required."
                });

            if (input == null ||
                input.EnterpriseId <= 0 ||
                string.IsNullOrWhiteSpace(input.DepartmentName))
            {
                return BadRequest(new
                {
                    message = "Select an enterprise and enter a department name."
                });
            }

            var name = input.DepartmentName.Trim();

            if (name.Length > 100)
                return BadRequest(new
                {
                    message = "Department name cannot exceed 100 characters."
                });

            var departmentColor = input.DepartmentColor ?? "#078889";

            if (!System.Text.RegularExpressions.Regex.IsMatch(
                departmentColor, "^#[0-9a-fA-F]{6}$"))
            {
                return BadRequest(new
                {
                    message = "Choose a valid department colour."
                });
            }

            if (!await IsLinkedToEnterprise(
                account.LoginAccountID, input.EnterpriseId))
            {
                return Forbid();
            }

            if (!await IsPrimarySubscriberForEnterprise(
                account, input.EnterpriseId))
            {
                return StatusCode(403, new
                {
                    message = "Only the primary enterprise subscriber can create departments."
                });
            }

            if (await _db.Department.AnyAsync(x =>
                x.EnterpriseId == input.EnterpriseId &&
                x.DepartmentName.ToLower() == name.ToLower()))
            {
                return Conflict(new
                {
                    message = "A department with this name already exists in this enterprise."
                });
            }

            // Use the configured SQL Server execution strategy.
            var strategy = _db.Database.CreateExecutionStrategy();

            try
            {
                await strategy.ExecuteAsync(async () =>
                {
                    using (var transaction =
                        await _db.Database.BeginTransactionAsync())
                    {
                        try
                        {
                            var department = new Department
                            {
                                EnterpriseId = input.EnterpriseId,
                                DepartmentName = name,
                                DepartmentColor = departmentColor,
                                Isactive = true,
                                CreatedDate = DateTimeOffset.UtcNow
                            };

                            _db.Department.Add(department);

                            await _db.SaveChangesAsync();

                            var existingLink =
                                await _db.LoginAccountDepartment.FirstOrDefaultAsync(x =>
                                    x.LoginAccountID == account.LoginAccountID &&
                                    x.DepartmentID == department.DepartmenId);

                            if (existingLink == null)
                            {
                                _db.LoginAccountDepartment.Add(
                                    new LoginAccountDepartment
                                    {
                                        LoginAccountID = account.LoginAccountID,
                                        DepartmentID = department.DepartmenId,
                                        IsActive = true
                                    });
                            }
                            else
                            {
                                existingLink.IsActive = true;
                            }

                            _db.AuditLogs.Add(new AuditLog {
                                EnterpriseId = input.EnterpriseId, DepartmentId = department.DepartmenId,
                                ActorLoginAccountId = account.LoginAccountID, ActorName = account.DisplayName ?? account.Username,
                                Action = "Create", Category = "Department", EntityType = "Department",
                                EntityName = name, Details = "Department created.",
                                OccurredUtc = DateTime.UtcNow
                            });
                            await _db.SaveChangesAsync();

                            await transaction.CommitAsync();
                        }
                        catch
                        {
                            await transaction.RollbackAsync();
                            throw;
                        }
                    }
                });

                return Ok(new
                {
                    message = "Department created successfully and linked to your account."
                });
            }
            catch (Exception ex)
            {
                // Log the actual exception using your application's logger.
                // Do not expose internal exception details to the client.

                return StatusCode(500, new
                {
                    message = "Unable to create the department. No changes were saved."
                });
            }
        }

        [HttpGet("Enterprises")]
        public async Task<IActionResult> GetMyEnterprises()
        {
            var account = await GetCustomerUser();
            if (account == null) return StatusCode(403, new { message = "Customer account permission is required." });
            var rows = await (from link in _db.LoginAccountEnterPrise
                              join enterprise in _db.EnterPrise on link.EnterPriseID equals enterprise.EnterPriseID
                              where link.LoginAccountID == account.LoginAccountID && link.IsActive == true && enterprise.IsActive == 1
                              orderby enterprise.EnterpriseName
                              select new { enterpriseId = enterprise.EnterPriseID, enterpriseName = enterprise.EnterpriseName })
                              .ToListAsync();
            return Ok(rows);
        }

        [HttpGet("Departments")]
        public async Task<IActionResult> GetDepartments([FromQuery] long enterpriseId)
        {
            var account = await GetCustomerUser();
            if (account == null) return StatusCode(403, new { message = "Customer account permission is required." });
            if (!await IsLinkedToEnterprise(account.LoginAccountID, enterpriseId)) return Forbid();
            var canDelete = await IsPrimarySubscriberForEnterprise(account, enterpriseId);
            var departments = await _db.Department.AsNoTracking()
                .Where(x => x.EnterpriseId == enterpriseId)
                .OrderBy(x => x.DepartmentName)
                .Select(x => new { departmentId = x.DepartmenId, departmentName = x.DepartmentName, departmentColor = x.DepartmentColor, isVisible = x.Isactive != false })
                .ToListAsync();

            var departmentIds = departments.Select(x => x.departmentId).ToList();
            var usageRows = await _db.FileContent.AsNoTracking()
                .Where(f => f.DepartmentId.HasValue && departmentIds.Contains(f.DepartmentId.Value) && f.IsDeleted == 0)
                .GroupBy(f => f.DepartmentId.Value)
                .Select(g => new { DepartmentId = g.Key, DocumentCount = g.Count() })
                .ToListAsync();
            var counts = usageRows.ToDictionary(x => x.DepartmentId, x => x.DocumentCount);

            var rows = departments.Select(d => new
            {
                d.departmentId,
                d.departmentName,
                d.departmentColor,
                d.isVisible,
                documentCount = counts.ContainsKey(d.departmentId) ? counts[d.departmentId] : 0,
                canDelete
            }).ToList();
            return Ok(rows);
        }

        [HttpGet("Departments/{departmentId:long}/Users")]
        public async Task<IActionResult> GetDepartmentUsers(long departmentId)
        {
            var account = await GetCustomerUser();
            if (account == null) return StatusCode(403, new { message = "Customer account permission is required." });
            var department = await _db.Department.AsNoTracking().FirstOrDefaultAsync(x => x.DepartmenId == departmentId && x.Isactive == true);
            if (department == null) return NotFound();
            if (!await IsLinkedToEnterprise(account.LoginAccountID, department.EnterpriseId)) return Forbid();

            var rows = await (from enterpriseLink in _db.LoginAccountEnterPrise
                              join user in _db.loginAccount on enterpriseLink.LoginAccountID equals user.LoginAccountID
                              join departmentLink in _db.LoginAccountDepartment.Where(x => x.DepartmentID == departmentId)
                                  on user.LoginAccountID equals departmentLink.LoginAccountID into links
                              from departmentLink in links.DefaultIfEmpty()
                              where enterpriseLink.EnterPriseID == department.EnterpriseId && enterpriseLink.IsActive == true && user.IsActive == true
                              orderby user.Username
                              select new {
                                  userId = user.LoginAccountID,
                                  username = user.Username,
                                  email = user.EmailAddress,
                                  isLinked = departmentLink != null && departmentLink.IsActive == true
                              }).ToListAsync();
            return Ok(rows);
        }


        [HttpGet("Departments/{departmentId:long}/delete-preview")]
        public async Task<IActionResult> GetDepartmentDeletePreview(long departmentId)
        {
            var account = await GetCustomerUser();
            if (account == null) return StatusCode(403, new { message = "Customer account permission is required." });

            var department = await _db.Department.AsNoTracking()
                .FirstOrDefaultAsync(x => x.DepartmenId == departmentId);
            if (department == null) return NotFound(new { message = "Department not found." });
            if (!await IsLinkedToEnterprise(account.LoginAccountID, department.EnterpriseId)) return Forbid();
            if (!await IsPrimarySubscriberForEnterprise(account, department.EnterpriseId))
                return StatusCode(403, new { message = "Only the primary subscriber can delete departments." });

            var files = await _db.FileContent.AsNoTracking()
                .Where(x => x.DepartmentId == departmentId)
                .Select(x => new { x.FileSize, x.IsDeleted })
                .ToListAsync();

            long totalBytes = 0;
            foreach (var file in files.Where(x => x.IsDeleted == 0))
            {
                long bytes;
                if (long.TryParse(file.FileSize, out bytes) && bytes > 0)
                    totalBytes = totalBytes > long.MaxValue - bytes ? long.MaxValue : totalBytes + bytes;
            }

            var hasIndexRecords = await _db.DocumentContentIndex.AnyAsync(x => x.DepartmentId == departmentId);
            var destinations = await _db.Department.AsNoTracking()
                .Where(x => x.EnterpriseId == department.EnterpriseId
                    && x.DepartmenId != departmentId && x.Isactive == true)
                .OrderBy(x => x.DepartmentName)
                .Select(x => new { departmentId = x.DepartmenId, departmentName = x.DepartmentName })
                .ToListAsync();

            return Ok(new
            {
                departmentId = department.DepartmenId,
                departmentName = department.DepartmentName,
                documentCount = files.Count(x => x.IsDeleted == 0),
                archivedRecordCount = files.Count(x => x.IsDeleted != 0),
                hasFileRecords = files.Count > 0 || hasIndexRecords,
                totalStorageBytes = totalBytes,
                totalStorageMb = Math.Round((decimal)totalBytes / (1024m * 1024m), 2),
                destinations
            });
        }

        [HttpPost("Departments/{departmentId:long}/delete")]
        public async Task<IActionResult> DeleteDepartment(long departmentId, [FromBody] DeleteDepartmentInput input)
        {
            var account = await GetCustomerUser();
            if (account == null) return StatusCode(403, new { message = "Customer account permission is required." });

            var department = await _db.Department.AsNoTracking()
                .FirstOrDefaultAsync(x => x.DepartmenId == departmentId);
            if (department == null) return NotFound(new { message = "Department not found." });
            if (!await IsLinkedToEnterprise(account.LoginAccountID, department.EnterpriseId)) return Forbid();
            if (!await IsPrimarySubscriberForEnterprise(account, department.EnterpriseId))
                return StatusCode(403, new { message = "Only the primary subscriber can delete departments." });

            var targetId = input?.TargetDepartmentId;
            var hasFileRecords = await _db.FileContent.AnyAsync(x => x.DepartmentId == departmentId)
                || await _db.DocumentContentIndex.AnyAsync(x => x.DepartmentId == departmentId);
            if (hasFileRecords && (!targetId.HasValue || targetId.Value <= 0))
                return Conflict(new { message = "This department contains documents. Select another department and move the documents before deletion." });

            if (targetId.HasValue)
            {
                if (targetId.Value == departmentId)
                    return BadRequest(new { message = "Choose a different destination department." });

                var destinationValid = await _db.Department.AnyAsync(x =>
                    x.DepartmenId == targetId.Value
                    && x.EnterpriseId == department.EnterpriseId
                    && x.Isactive == true);
                if (!destinationValid)
                    return BadRequest(new { message = "The destination must be an active department in the same enterprise." });
            }

            var strategy = _db.Database.CreateExecutionStrategy();
            try
            {
                var movedCount = 0;
                await strategy.ExecuteAsync(async () =>
                {
                    using (var transaction = await _db.Database.BeginTransactionAsync())
                    {
                        try
                        {
                            // Re-check inside the transaction to avoid deleting/moving against
                            // a department that changed after the initial validation.
                            var sourceExists = await _db.Department.AnyAsync(x =>
                                x.DepartmenId == departmentId && x.EnterpriseId == department.EnterpriseId);
                            if (!sourceExists)
                                throw new InvalidOperationException("The department no longer exists.");

                            var currentHasFiles = await _db.FileContent.AnyAsync(x => x.DepartmentId == departmentId)
                                || await _db.DocumentContentIndex.AnyAsync(x => x.DepartmentId == departmentId);
                            if (currentHasFiles && !targetId.HasValue)
                                throw new InvalidOperationException("Documents were added to this department. Select a destination department.");

                            if (targetId.HasValue)
                            {
                                var destinationValid = await _db.Department.AnyAsync(x =>
                                    x.DepartmenId == targetId.Value
                                    && x.EnterpriseId == department.EnterpriseId
                                    && x.Isactive == true);
                                if (!destinationValid)
                                    throw new InvalidOperationException("The destination department is no longer available.");

                                // Move metadata only; the stored binary/blob remains unchanged.
                                movedCount = await _db.Database.ExecuteSqlCommandAsync(
                                    "UPDATE dbo.FileContent SET DepartmentId = @targetId WHERE DepartmentId = @sourceId",
                                    new SqlParameter("@targetId", targetId.Value),
                                    new SqlParameter("@sourceId", departmentId));

                                await _db.Database.ExecuteSqlCommandAsync(
                                    "UPDATE dbo.DocumentContentIndex SET DepartmentId = @targetId WHERE DepartmentId = @sourceId",
                                    new SqlParameter("@targetId", targetId.Value),
                                    new SqlParameter("@sourceId", departmentId));
                            }

                            // Keep historical search/request records, but detach their
                            // optional department references before removing the department.
                            await _db.Database.ExecuteSqlCommandAsync(
                                "UPDATE dbo.DocumentSearchHistory SET DepartmentID = NULL WHERE DepartmentID = @sourceId",
                                new SqlParameter("@sourceId", departmentId));
                            await _db.Database.ExecuteSqlCommandAsync(
                                "UPDATE dbo.DepartmentCreationRequests SET DepartmentId = NULL WHERE DepartmentId = @sourceId",
                                new SqlParameter("@sourceId", departmentId));

                            var assignments = await _db.LoginAccountDepartment
                                .Where(x => x.DepartmentID == departmentId).ToListAsync();
                            if (assignments.Count > 0)
                            {
                                _db.LoginAccountDepartment.RemoveRange(assignments);
                                await _db.SaveChangesAsync();
                            }

                            var source = await _db.Department
                                .FirstOrDefaultAsync(x => x.DepartmenId == departmentId);
                            if (source == null)
                                throw new InvalidOperationException("The department no longer exists.");

                            _db.Department.Remove(source);
                            _db.AuditLogs.Add(new AuditLog {
                                EnterpriseId = department.EnterpriseId, DepartmentId = departmentId,
                                ActorLoginAccountId = account.LoginAccountID,
                                ActorName = account.DisplayName ?? account.Username,
                                Action = "Delete", Category = "Department", EntityType = "Department",
                                EntityName = department.DepartmentName, Details = "Department deleted.",
                                OccurredUtc = DateTime.UtcNow
                            });
                            await _db.SaveChangesAsync();
                            await transaction.CommitAsync();
                        }
                        catch
                        {
                            await transaction.RollbackAsync();
                            throw;
                        }
                    }
                });

                return Ok(new
                {
                    message = hasFileRecords
                        ? "Documents were moved successfully and the department was deleted."
                        : "Department deleted successfully.",
                    movedDocumentRecords = movedCount
                });
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { message = ex.Message });
            }
        }

        public class DepartmentSettingsInput
        {
            public string DepartmentName { get; set; }
            public string DepartmentColor { get; set; }
            public bool IsVisible { get; set; }
        }

        [HttpPut("Departments/{departmentId:long}")]
        public async Task<IActionResult> UpdateDepartmentSettings(long departmentId, [FromBody] DepartmentSettingsInput input)
        {
            var account = await GetCustomerUser();
            if (account == null) return StatusCode(403, new { message = "Customer account permission is required." });
            if (input == null) return BadRequest(new { message = "Department settings are required." });

            var name = (input.DepartmentName ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(name)) return BadRequest(new { message = "Department name is required." });
            if (name.Length > 100) return BadRequest(new { message = "Department name cannot exceed 100 characters." });
            var color = (input.DepartmentColor ?? string.Empty).Trim();
            if (!System.Text.RegularExpressions.Regex.IsMatch(color, "^#[0-9a-fA-F]{6}$"))
                return BadRequest(new { message = "Department colour must be a valid six-digit hex colour." });

            var department = await _db.Department.FirstOrDefaultAsync(x => x.DepartmenId == departmentId);
            if (department == null) return NotFound(new { message = "Department not found." });
            if (!await IsLinkedToEnterprise(account.LoginAccountID, department.EnterpriseId)) return Forbid();
            if (!await IsPrimarySubscriberForEnterprise(account, department.EnterpriseId))
                return StatusCode(403, new { message = "Only the primary enterprise subscriber can update department settings." });

            var normalized = name.ToLower();
            var duplicate = await _db.Department.AnyAsync(x => x.EnterpriseId == department.EnterpriseId
                && x.DepartmenId != departmentId && x.DepartmentName != null
                && x.DepartmentName.Trim().ToLower() == normalized);
            if (duplicate) return Conflict(new { message = "A department with this name already exists in this enterprise." });

            var previousName = department.DepartmentName;
            department.DepartmentName = name;
            department.DepartmentColor = color;
            department.Isactive = input.IsVisible;
            _db.AuditLogs.Add(new AuditLog {
                EnterpriseId = department.EnterpriseId, DepartmentId = departmentId,
                ActorLoginAccountId = account.LoginAccountID, ActorName = account.DisplayName ?? account.Username,
                Action = "Modify", Category = "Department", EntityType = "Department",
                EntityName = name, Details = "Department settings updated. Previous name: " + previousName,
                OccurredUtc = DateTime.UtcNow
            });
            await _db.SaveChangesAsync();
            return Ok(new { message = "Department settings updated successfully." });
        }

        public class DepartmentUserInput { public long UserId { get; set; } }

        [HttpPost("Departments/{departmentId:long}/Users")]
        public async Task<IActionResult> LinkDepartmentUser(long departmentId, [FromBody] DepartmentUserInput input)
        {
            var account = await GetCustomerUser();
            if (account == null) return StatusCode(403, new { message = "Customer account permission is required." });
            if (input == null || input.UserId <= 0) return BadRequest(new { message = "A valid user is required." });
            var department = await _db.Department.FirstOrDefaultAsync(x => x.DepartmenId == departmentId && x.Isactive == true);
            if (department == null) return NotFound(new { message = "Department not found." });
            if (!await IsLinkedToEnterprise(account.LoginAccountID, department.EnterpriseId)) return Forbid();
            if (!await IsPrimarySubscriberForEnterprise(account, department.EnterpriseId))
                return StatusCode(403, new { message = "Only the primary enterprise subscriber can manage department membership." });
            var enterpriseUser = await _db.LoginAccountEnterPrise.FirstOrDefaultAsync(x => x.LoginAccountID == input.UserId && x.EnterPriseID == department.EnterpriseId && x.IsActive == true);
            var userExists = await _db.loginAccount.AnyAsync(x => x.LoginAccountID == input.UserId && x.IsActive == true);
            if (enterpriseUser == null || !userExists) return BadRequest(new { message = "Only active users linked to your enterprise can be assigned to its departments." });
            var assignment = await _db.LoginAccountDepartment.FirstOrDefaultAsync(x => x.LoginAccountID == input.UserId && x.DepartmentID == departmentId);
            if (assignment == null) _db.LoginAccountDepartment.Add(new LoginAccountDepartment { LoginAccountID = input.UserId, DepartmentID = departmentId, IsActive = true });
            else assignment.IsActive = true;
            await _db.SaveChangesAsync();
            var targetUser = await _db.loginAccount.AsNoTracking().Where(x => x.LoginAccountID == input.UserId)
                .Select(x => x.DisplayName ?? x.Username).FirstOrDefaultAsync();
            _db.AuditLogs.Add(new AuditLog {
                EnterpriseId = department.EnterpriseId, DepartmentId = departmentId,
                ActorLoginAccountId = account.LoginAccountID, ActorName = account.DisplayName ?? account.Username,
                Action = "Add member", Category = "Team", EntityType = "Team member",
                EntityName = targetUser, Details = "Member assigned to department " + department.DepartmentName + ".",
                OccurredUtc = DateTime.UtcNow
            });
            await _db.SaveChangesAsync();
            return Ok(new { message = "User linked to department." });
        }

        [HttpDelete("Departments/{departmentId:long}/Users/{userId:long}")]
        public async Task<IActionResult> UnlinkDepartmentUser(long departmentId, long userId)
        {
            var account = await GetCustomerUser();
            if (account == null) return StatusCode(403, new { message = "Customer account permission is required." });
            var department = await _db.Department.FirstOrDefaultAsync(x => x.DepartmenId == departmentId && x.Isactive == true);
            if (department == null) return NotFound();
            if (!await IsLinkedToEnterprise(account.LoginAccountID, department.EnterpriseId)) return Forbid();
            if (!await IsPrimarySubscriberForEnterprise(account, department.EnterpriseId))
                return StatusCode(403, new { message = "Only the primary enterprise subscriber can manage department membership." });
            var assignment = await _db.LoginAccountDepartment.FirstOrDefaultAsync(x => x.DepartmentID == departmentId && x.LoginAccountID == userId);
            if (assignment == null) return NotFound();
            assignment.IsActive = false;
            await _db.SaveChangesAsync();
            var targetUser = await _db.loginAccount.AsNoTracking().Where(x => x.LoginAccountID == userId)
                .Select(x => x.DisplayName ?? x.Username).FirstOrDefaultAsync();
            _db.AuditLogs.Add(new AuditLog {
                EnterpriseId = department.EnterpriseId, DepartmentId = departmentId,
                ActorLoginAccountId = account.LoginAccountID, ActorName = account.DisplayName ?? account.Username,
                Action = "Remove member", Category = "Team", EntityType = "Team member",
                EntityName = targetUser, Details = "Member removed from department " + department.DepartmentName + ".",
                OccurredUtc = DateTime.UtcNow
            });
            await _db.SaveChangesAsync();
            return Ok(new { message = "User unlinked from department." });
        }
    }
}
