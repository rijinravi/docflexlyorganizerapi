using EnterpriseContentOrganizerAPI.Data;
using EnterpriseContentOrganizerAPI.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace EnterpriseContentOrganizerAPI.Service
{
    #region "Interfaces"
    public interface ILoginaccountService
    {
        Task<LoginAccount> GetLogin(string Loginuser);

        Task<LoginAccount> Getlogindata(string username, string password);

        Task<LoginAccount> Getlogindata(long LoginAccountID);

        Task<List<LoginAccount>> GetlogindataList();

        Task<Boolean> CreateLoginuser(LoginAccount model);
    }
    #endregion

    #region "Methods"
    public class LoginaccountService : ILoginaccountService
    {
        private readonly DataDbContext _DbContext;
        private readonly IPasswordHasher<LoginAccount> _passwordHasher;

        public LoginaccountService(DataDbContext DbContext, IPasswordHasher<LoginAccount> passwordHasher)
        {
            _DbContext = DbContext;
            _passwordHasher = passwordHasher;
        }
        public async Task<LoginAccount> GetLogin(string Loginuser)
        {
            if (string.IsNullOrWhiteSpace(Loginuser))
                return null;

            var loginIdentifier = Loginuser.Trim();

            return await _DbContext.loginAccount.FirstOrDefaultAsync(u =>
                (u.Username == loginIdentifier || u.EmailAddress == loginIdentifier) &&
                u.IsActive == true);
        }

        public async Task<LoginAccount> Getlogindata(string username, string password)
        {
            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
                return null;

            var loginIdentifier = username.Trim();

            // The login form accepts either the account username or registered email.
            var login = await _DbContext.loginAccount.FirstOrDefaultAsync(u =>
                (u.Username == loginIdentifier || u.EmailAddress == loginIdentifier) &&
                u.IsActive == true);

            if (login == null || string.IsNullOrEmpty(login.Password))
                return null;

            // Verify ASP.NET Core Identity hashes. Also migrate legacy plaintext
            // passwords only when the stored value is not an Identity hash.
            var verification = _passwordHasher.VerifyHashedPassword(
                login,
                login.Password,
                password);

            if (verification == PasswordVerificationResult.Failed)
            {
                var looksLikeIdentityHash = login.Password.StartsWith(
                    "AQAAAA",
                    StringComparison.Ordinal);

                if (looksLikeIdentityHash ||
                    !string.Equals(login.Password, password, StringComparison.Ordinal))
                {
                    return null;
                }

                login.Password = _passwordHasher.HashPassword(login, password);
                await _DbContext.SaveChangesAsync();
            }
            else if (verification == PasswordVerificationResult.SuccessRehashNeeded)
            {
                login.Password = _passwordHasher.HashPassword(login, password);
                await _DbContext.SaveChangesAsync();
            }

            return login;
        }

        public async Task<LoginAccount> Getlogindata(long LoginAccountID)
        {
            var login = await _DbContext.loginAccount.FirstOrDefaultAsync(u => u.LoginAccountID == LoginAccountID);

            if (login == null)
            {
                return null;
            }
            return login;
        }
        public async Task<List<LoginAccount>> GetlogindataList()
        {
            var login = await _DbContext.loginAccount.ToListAsync();

            if (login == null)
            {
                return null;
            }
            return login;
        }
        public async Task<Boolean> CreateLoginuser(LoginAccount model)
        {
            try
            {
                LoginAccount loginaccount = new LoginAccount();
                loginaccount.Username = model.Username;
                loginaccount.Password = _passwordHasher.HashPassword(loginaccount, model.Password);
                loginaccount.EmailAddress = model.EmailAddress;
                loginaccount.DisplayName = string.IsNullOrWhiteSpace(model.DisplayName)
                    ? null
                    : model.DisplayName.Trim();
                loginaccount.MobileNumber = string.IsNullOrWhiteSpace(model.MobileNumber) ? null : model.MobileNumber.Trim();
                loginaccount.IsActive = true;
                loginaccount.IsSpecialUser = model.IsSpecialUser;
                loginaccount.CreatedDate = DateTimeOffset.UtcNow;

                _DbContext.loginAccount.Add(loginaccount);
                await _DbContext.SaveChangesAsync();

            }
            catch (Exception)
            {

                return false;
            }

            return true;

        }
    }

    #endregion
}
