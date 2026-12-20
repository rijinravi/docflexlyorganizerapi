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
    public interface IEnterpriseService
    {
        Task<EnterPrise> GetEnterPriseData(long enterPriseID);
        Task<List<EnterPrise>> GetEnterPriseDataList();
        Task<bool> CreateEnterPrise(EnterPrise model);
    }
    #endregion

    #region "Methods"
    public class EnterpriseService : IEnterpriseService
    {
        private readonly DataDbContext _DbContext;

        public EnterpriseService(DataDbContext DbContext)
        {
            _DbContext = DbContext;
        }

        public async Task<EnterPrise> GetEnterPriseData(long enterPriseID)
        {
            var enterprise = await _DbContext.EnterPrise
                .FirstOrDefaultAsync(x => x.EnterPriseID == enterPriseID);

            if (enterprise == null)
            {
                return null;
            }

            return enterprise;
        }

        public async Task<List<EnterPrise>> GetEnterPriseDataList()
        {
            var enterprise = await _DbContext.EnterPrise.ToListAsync();

            if (enterprise == null)
            {
                return null;
            }

            return enterprise;
        }

        public async Task<bool> CreateEnterPrise(EnterPrise model)
        {
            try
            {
                EnterPrise enterprise = new EnterPrise();

                enterprise.EnterpriseName = model.EnterpriseName;
                enterprise.EnterpriseKey = Guid.NewGuid();

                enterprise.PrimaryAddressLine1 = model.PrimaryAddressLine1;
                enterprise.PrimaryAddressLine2 = model.PrimaryAddressLine2;
                enterprise.PrimaryCity = model.PrimaryCity;
                enterprise.PrimaryState = model.PrimaryState;
                enterprise.PrimaryZip = model.PrimaryZip;

                enterprise.BillingAddressLine1 = model.BillingAddressLine1;
                enterprise.BillingAddressLine2 = model.BillingAddressLine2;
                enterprise.BillingCity = model.BillingCity;
                enterprise.BillingState = model.BillingState;
                enterprise.BillingZip = model.BillingZip;

                enterprise.HomePhone = model.HomePhone;
                enterprise.CellPhone = model.CellPhone;
                enterprise.OfficePhone = model.OfficePhone;
                enterprise.FaxNumber = model.FaxNumber;

                enterprise.EmailAddress = model.EmailAddress;

                enterprise.IsActive = 1;
                enterprise.CreatedDate = DateTimeOffset.Now;

                _DbContext.EnterPrise.Add(enterprise);

                await _DbContext.SaveChangesAsync();
            }
            catch (Exception)
            {
                return false;
            }

            return true;
        }

        public async Task<bool> UpdateEnterPrise(EnterPrise model)
        {
            try
            {
                var enterprise = await _DbContext.EnterPrise
                    .FirstOrDefaultAsync(x => x.EnterPriseID == model.EnterPriseID);

                if (enterprise == null)
                    return false;

                enterprise.EnterpriseName = model.EnterpriseName;

                enterprise.PrimaryAddressLine1 = model.PrimaryAddressLine1;
                enterprise.PrimaryAddressLine2 = model.PrimaryAddressLine2;
                enterprise.PrimaryCity = model.PrimaryCity;
                enterprise.PrimaryState = model.PrimaryState;
                enterprise.PrimaryZip = model.PrimaryZip;

                enterprise.BillingAddressLine1 = model.BillingAddressLine1;
                enterprise.BillingAddressLine2 = model.BillingAddressLine2;
                enterprise.BillingCity = model.BillingCity;
                enterprise.BillingState = model.BillingState;
                enterprise.BillingZip = model.BillingZip;

                enterprise.HomePhone = model.HomePhone;
                enterprise.CellPhone = model.CellPhone;
                enterprise.OfficePhone = model.OfficePhone;
                enterprise.FaxNumber = model.FaxNumber;

                enterprise.EmailAddress = model.EmailAddress;
                enterprise.IsActive = model.IsActive;

                await _DbContext.SaveChangesAsync();
            }
            catch (Exception)
            {
                return false;
            }

            return true;
        }

        public async Task<bool> DeleteEnterPrise(long enterPriseID)
        {
            try
            {
                var enterprise = await _DbContext.EnterPrise
                    .FirstOrDefaultAsync(x => x.EnterPriseID == enterPriseID);

                if (enterprise == null)
                    return false;

                _DbContext.EnterPrise.Remove(enterprise);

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
