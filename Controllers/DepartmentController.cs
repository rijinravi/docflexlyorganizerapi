using EnterpriseContentOrganizerAPI.Data;
using EnterpriseContentOrganizerAPI.Models;
using EnterpriseContentOrganizerAPI.Service;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;

namespace EnterpriseContentOrganizerAPI.Controllers
{
    [Authorize]
    public class DepartmentController : Controller
    {
        private readonly IDepartmentService _departmentService;
        private readonly DataDbContext _db;

        public DepartmentController(
            IDepartmentService departmentService,
            DataDbContext db)
        {
            _departmentService = departmentService;
            _db = db;
        }

        private async Task<long?> GetCurrentLoginAccountId()
        {
            var username = User.FindFirst(ClaimTypes.Name)?.Value
                ?? User.Identity?.Name;

            if (string.IsNullOrWhiteSpace(username))
                return null;

            return await _db.loginAccount
                .Where(x => x.Username == username && x.IsActive == true)
                .Select(x => (long?)x.LoginAccountID)
                .FirstOrDefaultAsync();
        }

        [HttpGet]
        [Route("GetDepartmentData/{departmentID:long}")]
        public async Task<IActionResult> GetDepartmentData(long departmentID)
        {
            var userId = await GetCurrentLoginAccountId();
            if (userId == null) return Unauthorized();

            var allowed = await _departmentService.GetDepartmentDataList(userId.Value);
            var department = allowed.FirstOrDefault(x => x.DepartmenId == departmentID);
            if (department == null)
            {
                return NotFound();
            }

            return Ok(department);
        }

        [HttpGet]
        [Route("GetDepartmentDataList")]
        public async Task<IActionResult> GetDepartmentDataList()
        {
            var userId = await GetCurrentLoginAccountId();
            if (userId == null) return Unauthorized();

            return Ok(await _departmentService.GetDepartmentDataList(userId.Value));
        }

        // Keep the old route for compatibility, but never trust the user ID
        // supplied in the URL. The authenticated identity is authoritative.
        [HttpGet]
        [Route("GetDepartmentDataListofuser/{UserId:long}")]
        public async Task<IActionResult> GetDepartmentDataListofuser(long UserId)
        {
            var userId = await GetCurrentLoginAccountId();
            if (userId == null) return Unauthorized();

            return Ok(await _departmentService.GetDepartmentDataListofUser(userId.Value));
        }

        [HttpPost("GetDepartmentByEnterpriseId")]
        public async Task<IActionResult> GetDepartmentByEnterpriseId(
            [FromBody] DepartmentAndEnterpriseModel requestModel)
        {
            var userId = await GetCurrentLoginAccountId();
            if (userId == null) return Unauthorized();
            if (requestModel == null || requestModel.EnterpriseId <= 0)
                return BadRequest("A valid enterprise is required.");

            var result = await _departmentService.GetDepartmentByEnterpriseId(
                requestModel, userId.Value);

            // An empty list is valid: the user may have no active assignments.
            return Ok(result);
        }

        [HttpPost]
        [Route("CreateDepartment")]
        public async Task<IActionResult> CreateDepartment([FromBody] Department model)
        {
            if (model == null) return BadRequest("Department details are required.");

            // This legacy endpoint must not allow ordinary users to create departments.
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity?.Name;
            var isAdministrator = !string.IsNullOrWhiteSpace(username) &&
                await _db.loginAccount.AnyAsync(x =>
                    x.Username == username && x.IsActive == true && x.IsSuperAdmin == true);

            if (!isAdministrator) return Forbid();

            var created = await _departmentService.CreateDepartment(model);
            if (created)
            {
                return Ok(new
                {
                    message = "Department created successfully."
                });
            }

            return BadRequest("Unable to create department.");
        }
    }
}
