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
    public interface ILoginAccountEnterPriseService
    {
        Task<List<LoginAccountEnterPriseDto>> GetLoginAccountEnterPriseData(long loginAccountid);
        Task<List<LoginAccountEnterPriseDto>> GetLoginAccountEnterPriseDataList();
        Task<Boolean> CreateLoginAccountEnterPrise(LoginAccountEnterPrise model);
    }
    #endregion

    #region "Methods"
    public class LoginAccountEnterPriseService : ILoginAccountEnterPriseService
    {
        private readonly DataDbContext _DbContext;

        public LoginAccountEnterPriseService(DataDbContext DbContext)
        {
            _DbContext = DbContext;

        }

        private async Task AttachEnterpriseStorageUsage(List<LoginAccountEnterPriseDto> enterprises)
        {
            if (enterprises == null || enterprises.Count == 0) return;
            var ids = enterprises.Select(x => x.EnterPriseID).Distinct().ToList();
            var rows = await (
                from file in _DbContext.FileContent.AsNoTracking()
                join department in _DbContext.Department.AsNoTracking()
                    on file.DepartmentId equals department.DepartmenId
                where ids.Contains(department.EnterpriseId) && file.IsDeleted == 0
                select new { department.EnterpriseId, file.FileSize }
            ).ToListAsync();

            var usage = ids.ToDictionary(id => id, id => new { Bytes = 0L, Count = 0 });
            foreach (var row in rows)
            {
                long bytes;
                if (!long.TryParse(row.FileSize, out bytes) || bytes < 0) bytes = 0;
                var current = usage[row.EnterpriseId];
                usage[row.EnterpriseId] = new { Bytes = current.Bytes > long.MaxValue - bytes ? long.MaxValue : current.Bytes + bytes, Count = current.Count + 1 };
            }

            foreach (var enterprise in enterprises)
            {
                var item = usage[enterprise.EnterPriseID];
                enterprise.TotalStorageBytes = item.Bytes;
                enterprise.TotalStorageMB = Math.Round((decimal)item.Bytes / (1024m * 1024m), 2);
                enterprise.DocumentCount = item.Count;
            }
        }

        public async Task<List<LoginAccountEnterPriseDto>> GetLoginAccountEnterPriseData(long loginAccountID)
        {
            var result = await (
                from le in _DbContext.LoginAccountEnterPrise
                join la in _DbContext.loginAccount
                    on le.LoginAccountID equals la.LoginAccountID
                join ep in _DbContext.EnterPrise
                    on le.EnterPriseID equals ep.EnterPriseID
                where le.LoginAccountID == loginAccountID
                    && le.IsActive == true
                    && la.IsActive == true
                    && ep.IsActive == 1
                select new LoginAccountEnterPriseDto
                {
                    LoginAccountEnterPriseID = le.LoginAccountEnterPriseID,
                    LoginAccountID = la.LoginAccountID,
                    EnterPriseID = ep.EnterPriseID,
                    EnterpriseName = ep.EnterpriseName,

                    IsActive = le.IsActive
                }).ToListAsync();

            await AttachEnterpriseStorageUsage(result);
            return result;
        }

        public async Task<List<LoginAccountEnterPriseDto>> GetLoginAccountEnterPriseDataList()
        {
            var result = await (
                from le in _DbContext.LoginAccountEnterPrise
                join la in _DbContext.loginAccount
                    on le.LoginAccountID equals la.LoginAccountID
                join ep in _DbContext.EnterPrise
                    on le.EnterPriseID equals ep.EnterPriseID
                select new LoginAccountEnterPriseDto
                {
                    LoginAccountEnterPriseID = le.LoginAccountEnterPriseID,
                    LoginAccountID = la.LoginAccountID,
                    EnterPriseID = ep.EnterPriseID,
                    EnterpriseName = ep.EnterpriseName,

                    IsActive = le.IsActive
                }).ToListAsync();

            await AttachEnterpriseStorageUsage(result);
            return result;
        }

        public async Task<bool> CreateLoginAccountEnterPrise(LoginAccountEnterPrise model)
        {
            try
            {
                if (model == null || model.LoginAccountID <= 0 || model.EnterPriseID <= 0)
                    return false;

                var existingActiveLink = await _DbContext.LoginAccountEnterPrise.AnyAsync(x =>
                    x.LoginAccountID == model.LoginAccountID && x.IsActive == true);
                if (existingActiveLink)
                    return false;

                LoginAccountEnterPrise data = new LoginAccountEnterPrise();

                data.LoginAccountID = model.LoginAccountID;
                data.EnterPriseID = model.EnterPriseID;
                data.IsActive = true;

                _DbContext.LoginAccountEnterPrise.Add(data);

                await _DbContext.SaveChangesAsync();
            }
            catch
            {
                return false;
            }

            return true;
        }

        public async Task<bool> UpdateLoginAccountEnterPrise(LoginAccountEnterPrise model)
        {
            try
            {
                var data = await _DbContext.LoginAccountEnterPrise
                    .FirstOrDefaultAsync(x => x.LoginAccountEnterPriseID == model.LoginAccountEnterPriseID);

                if (data == null)
                    return false;

                var conflictingActiveLink = await _DbContext.LoginAccountEnterPrise.AnyAsync(x =>
                    x.LoginAccountEnterPriseID != model.LoginAccountEnterPriseID &&
                    x.LoginAccountID == model.LoginAccountID && x.IsActive == true &&
                    model.IsActive == true);
                if (conflictingActiveLink)
                    return false;

                data.LoginAccountID = model.LoginAccountID;
                data.EnterPriseID = model.EnterPriseID;
                data.IsActive = model.IsActive;

                await _DbContext.SaveChangesAsync();
            }
            catch
            {
                return false;
            }

            return true;
        }

        public async Task<bool> DeleteLoginAccountEnterPrise(long loginAccountEnterPriseID)
        {
            try
            {
                var data = await _DbContext.LoginAccountEnterPrise
                    .FirstOrDefaultAsync(x => x.LoginAccountEnterPriseID == loginAccountEnterPriseID);

                if (data == null)
                    return false;

                _DbContext.LoginAccountEnterPrise.Remove(data);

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
