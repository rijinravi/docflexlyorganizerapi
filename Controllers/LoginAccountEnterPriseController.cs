using EnterpriseContentOrganizerAPI.Data;
using EnterpriseContentOrganizerAPI.Models;
using EnterpriseContentOrganizerAPI.Service;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Security.Claims;
using System.Text;
using System.Threading.Tasks;

namespace EnterpriseContentOrganizerAPI.Controllers
{
    public class LoginAccountEnterPriseController : Controller
    {
        private readonly ILoginAccountEnterPriseService _loginAccountEnterPriseService;      
        private readonly DataDbContext _DbContext;
        private readonly IConfiguration _configuration;


        public LoginAccountEnterPriseController(IConfiguration configuration, ILoginAccountEnterPriseService loginAccountEnterPriseService,  DataDbContext DbContext)
        {
            _configuration = configuration;
            _loginAccountEnterPriseService = loginAccountEnterPriseService;
            _DbContext = DbContext;          
        }


        private async Task<bool> IsSuperAdmin()
        {
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity?.Name;
            return !string.IsNullOrWhiteSpace(username) && await _DbContext.loginAccount.AnyAsync(x =>
                x.Username == username && x.IsActive == true && x.IsSuperAdmin == true);
        }

        [Authorize]
        [HttpGet]
        [Route("Loginaccount/GetLoginAccountEnterPriseData/{loginAccountId}")] 
        public async Task<IActionResult> GetLoginAccountEnterPriseData(long loginAccountId)
        {
            try
            {
                // Resolve the account from the authenticated JWT, rather than trusting
                // a client-supplied LoginAccountID in the URL.
                var username = User.FindFirst(ClaimTypes.Name)?.Value
                    ?? User.Identity?.Name;

                if (string.IsNullOrWhiteSpace(username))
                    return Unauthorized();

                var currentUser = await _DbContext.loginAccount
                    .FirstOrDefaultAsync(x => x.Username == username && x.IsActive == true);

                if (currentUser == null)
                    return Unauthorized();

                if (loginAccountId != currentUser.LoginAccountID && !await IsSuperAdmin())
                    return Forbid();

                var login = await _loginAccountEnterPriseService
                    .GetLoginAccountEnterPriseData(loginAccountId);
                return Ok(login);
            }
            catch (Exception ex)
            {

                throw new ApplicationException("Error occured while retrieving GetLoginAccountEnterPriseData() Information." + ex.ToString());
            }
        }

        [Authorize]
        [HttpGet]
        [Route("Loginaccount/GetLoginAccountEnterPriseDataList")]
        public async Task<IActionResult> GetLoginAccountEnterPriseDataList()
        {
            try
            {
                if (!await IsSuperAdmin()) return Forbid();
                var login = await _loginAccountEnterPriseService.GetLoginAccountEnterPriseDataList();
                return Ok(login);
            }
            catch (Exception ex)
            {

                throw new ApplicationException("Error occured while retrieving GetLoginAccountEnterPriseDataList() list Information." + ex.ToString());
            }
        }


        [Authorize]
        [HttpPost]
        [Route("Loginaccount/CreateLoginAccountEnterPrise")]
        public async Task<IActionResult> CreateLoginAccountEnterPrise([FromBody] LoginAccountEnterPrise model)
        {
            try
            {
                if (!await IsSuperAdmin()) return Forbid();

                //var login = await _loginAccountEnterPriseService.GetLoginAccountEnterPriseData(model.LoginAccountID);

                //if (login != null)
                //{
                //    return StatusCode(StatusCodes.Status200OK, new[] { "Create Login Account User", "The user already exist" });

                //}

                var loginuser = await _loginAccountEnterPriseService.CreateLoginAccountEnterPrise(model);
                return Ok(loginuser);
            }
            catch (Exception ex)
            {

                throw new ApplicationException("Error occured while creating Login Account User." + ex.ToString());
            }
        }

    }
}
