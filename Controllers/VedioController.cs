using EnterpriseContentOrganizerAPI.Data;
using EnterpriseContentOrganizerAPI.Models;
using EnterpriseContentOrganizerAPI.Service;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using System;
using System.Threading.Tasks;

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
