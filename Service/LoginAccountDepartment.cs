using EnterpriseContentOrganizerAPI.Data;
using EnterpriseContentOrganizerAPI.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace EnterpriseContentOrganizerAPI.Service
{
    #region "Interfaces"
    public interface ILoginAccountDepartmentService
    {
        Task<LoginAccountDepartmentDto> GetLoginAccountDepartmentData(long loginAccountid);
        Task<List<LoginAccountDepartmentDto>> GetLoginAccountDepartmentDataList();

        Task<Boolean> CreateLoginAccountDepartment(LoginAccountDepartment model);
    }
    #endregion

    #region "Methods"
    public class LoginAccountDepartmentService : ILoginAccountDepartmentService
    {
        private readonly DataDbContext _DbContext;

        public LoginAccountDepartmentService(DataDbContext DbContext)
        {
            _DbContext = DbContext;

        }

        public async Task<LoginAccountDepartmentDto> GetLoginAccountDepartmentData(long loginAccountid)
        {
            var result = await (
                from lad in _DbContext.LoginAccountDepartment
                join la in _DbContext.loginAccount
                    on lad.LoginAccountID equals la.LoginAccountID
                join d in _DbContext.Department
                    on lad.DepartmentID equals d.DepartmenId
                where lad.LoginAccountID == loginAccountid
                select new LoginAccountDepartmentDto
                {
                    LoginAccountDepartmentID = lad.LoginAccountDepartmentID,
                    LoginAccountID = la.LoginAccountID,
                    DepartmentID = d.DepartmenId,
                    DepartmentName = d.DepartmentName,
                    IsActive = lad.IsActive
                }).FirstOrDefaultAsync();

            return result;
        }

        public async Task<List<LoginAccountDepartmentDto>> GetLoginAccountDepartmentDataList()
        {
            return await (
                from lad in _DbContext.LoginAccountDepartment
                join la in _DbContext.loginAccount
                    on lad.LoginAccountID equals la.LoginAccountID
                join d in _DbContext.Department
                    on lad.DepartmentID equals d.DepartmenId
                select new LoginAccountDepartmentDto
                {
                    LoginAccountDepartmentID = lad.LoginAccountDepartmentID,
                    LoginAccountID = la.LoginAccountID,
                    DepartmentID = d.DepartmenId,
                    DepartmentName = d.DepartmentName,
                    IsActive = lad.IsActive
                }).ToListAsync();
        }

        public async Task<bool> CreateLoginAccountDepartment(LoginAccountDepartment model)
        {
            try
            {
                LoginAccountDepartment data = new LoginAccountDepartment();

                data.LoginAccountID = model.LoginAccountID;
                data.DepartmentID = model.DepartmentID;
                data.IsActive = true;

                _DbContext.LoginAccountDepartment.Add(data);

                await _DbContext.SaveChangesAsync();
            }
            catch
            {
                return false;
            }

            return true;
        }

        public async Task<bool> UpdateLoginAccountDepartment(LoginAccountDepartment model)
        {
            try
            {
                var data = await _DbContext.LoginAccountDepartment
                    .FirstOrDefaultAsync(x => x.LoginAccountDepartmentID == model.LoginAccountDepartmentID);

                if (data == null)
                    return false;

                data.LoginAccountID = model.LoginAccountID;
                data.DepartmentID = model.DepartmentID;
                data.IsActive = model.IsActive;

                await _DbContext.SaveChangesAsync();
            }
            catch
            {
                return false;
            }

            return true;
        }

        public async Task<bool> DeleteLoginAccountDepartment(long loginAccountDepartmentID)
        {
            try
            {
                var data = await _DbContext.LoginAccountDepartment
                    .FirstOrDefaultAsync(x => x.LoginAccountDepartmentID == loginAccountDepartmentID);

                if (data == null)
                    return false;

                _DbContext.LoginAccountDepartment.Remove(data);

                await _DbContext.SaveChangesAsync();
            }
            catch
            {
                return false;
            }

            return true;
        }
    }

    #endregion
}
