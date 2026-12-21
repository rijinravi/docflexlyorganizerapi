using EnterpriseContentOrganizerAPI.Data;
using EnterpriseContentOrganizerAPI.Models;
using EnterpriseContentOrganizerAPI.Service;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseContentOrganizerAPI.Controllers
{
    public class VedioController : Controller
    {
        private readonly IVedioService _vedioService;
        private readonly DataDbContext _DbContext;
        private readonly IConfiguration _configuration;

        public VedioController(IConfiguration configuration, IVedioService vedioService, DataDbContext DbContext)
        {
            _configuration = configuration;
            _vedioService = vedioService;
            _DbContext = DbContext;
        }

        [Authorize]
        [HttpGet]
        [Route("GetMeetings/{EnterpriseID}")]
        public async Task<IActionResult> GetMeetings(long EnterpriseID)
        {
            try
            {
                var username = User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity?.Name;
                if (string.IsNullOrWhiteSpace(username)) return Unauthorized();

                var account = await _DbContext.loginAccount
                    .FirstOrDefaultAsync(x => x.Username == username && x.IsActive == true);
                if (account == null) return Unauthorized();

                var enterpriseIsActive = await _DbContext.EnterPrise
                    .AnyAsync(x => x.EnterPriseID == EnterpriseID && x.IsActive == 1);
                if (!enterpriseIsActive) return NotFound();

                if (account.IsSuperAdmin != true)
                {
                    var isLinked = await _DbContext.LoginAccountEnterPrise.AnyAsync(x =>
                        x.LoginAccountID == account.LoginAccountID &&
                        x.EnterPriseID == EnterpriseID &&
                        x.IsActive == true);
                    if (!isLinked) return Forbid();
                }

                var department = await _vedioService.GetMeetings(EnterpriseID);
                return Ok(department);
            }
            catch (Exception ex)
            {

                throw new ApplicationException("Error occured while retrieving LatestMeeting() Information." + ex.ToString());
            }
        }
    }
}
