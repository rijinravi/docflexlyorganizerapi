using EnterpriseContentOrganizerAPI.Data;
using EnterpriseContentOrganizerAPI.Models;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace EnterpriseContentOrganizerAPI.Service
{
    public interface IDepartmentService
    {
        Task<Department> GetDepartmentData(long departmentID);
        Task<List<Department>> GetDepartmentDataList(long userId);
        Task<List<Department>> GetDepartmentDataListofUser(long userId);
        Task<bool> CreateDepartment(Department model);
        Task<List<DepartmentAndEnterpriseViewModel>> GetDepartmentByEnterpriseId(
            DepartmentAndEnterpriseModel request, long userId);
    }

    public class DepartmentService : IDepartmentService
    {
        private readonly DataDbContext _db;

        public DepartmentService(DataDbContext db)
        {
            _db = db;
        }

        // This method is for internal/admin use only. User-facing endpoints must
        // use one of the user-scoped methods below.
        public Task<Department> GetDepartmentData(long departmentID)
        {
            return _db.Department
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.DepartmenId == departmentID);
        }


        private async Task<Dictionary<long, Tuple<long, int>>> GetDepartmentUsage(IEnumerable<long> departmentIds)
        {
            var ids = departmentIds.Distinct().ToList();
            var result = ids.ToDictionary(id => id, id => Tuple.Create(0L, 0));
            if (ids.Count == 0) return result;

            var rows = await _db.FileContent.AsNoTracking()
                .Where(f => f.IsDeleted == 0 && f.DepartmentId.HasValue && ids.Contains(f.DepartmentId.Value))
                .Select(f => new { DepartmentId = f.DepartmentId.Value, f.FileSize })
                .ToListAsync();

            foreach (var row in rows)
            {
                long bytes;
                if (!long.TryParse(row.FileSize, out bytes) || bytes < 0) bytes = 0;
                var current = result[row.DepartmentId];
                result[row.DepartmentId] = Tuple.Create(
                    current.Item1 > long.MaxValue - bytes ? long.MaxValue : current.Item1 + bytes,
                    current.Item2 + 1);
            }
            return result;
        }

        private static decimal ToMegabytes(long bytes)
        {
            return Math.Round((decimal)bytes / (1024m * 1024m), 2);
        }

        private IQueryable<Department> GetAccessibleDepartments(long userId)
        {
            return
                from d in _db.Department
                join e in _db.EnterPrise on d.EnterpriseId equals e.EnterPriseID
                join da in _db.LoginAccountDepartment on d.DepartmenId equals da.DepartmentID
                join ea in _db.LoginAccountEnterPrise on e.EnterPriseID equals ea.EnterPriseID
                where da.LoginAccountID == userId
                      && da.IsActive == true
                      && ea.LoginAccountID == userId
                      && ea.IsActive == true
                      && d.Isactive == true
                      && e.IsActive == 1
                select d;
        }

        public async Task<List<Department>> GetDepartmentDataList(long userId)
        {
            var departments = await GetAccessibleDepartments(userId)
                .AsNoTracking()
                .Distinct()
                .OrderBy(x => x.DepartmentName)
                .ToListAsync();

            var usage = await GetDepartmentUsage(departments.Select(x => x.DepartmenId));
            foreach (var department in departments)
            {
                var item = usage[department.DepartmenId];
                department.TotalStorageBytes = item.Item1;
                department.TotalStorageMB = ToMegabytes(item.Item1);
                department.DocumentCount = item.Item2;
            }
            return departments;
        }

        public Task<List<Department>> GetDepartmentDataListofUser(long userId)
        {
            return GetDepartmentDataList(userId);
        }

        public async Task<List<DepartmentAndEnterpriseViewModel>> GetDepartmentByEnterpriseId(
            DepartmentAndEnterpriseModel request, long userId)
        {
            if (request == null || userId <= 0)
                return new List<DepartmentAndEnterpriseViewModel>();

            var query =
                from d in GetAccessibleDepartments(userId)
                join e in _db.EnterPrise on d.EnterpriseId equals e.EnterPriseID
                where d.EnterpriseId == request.EnterpriseId
                select new DepartmentAndEnterpriseViewModel
                {
                    DepartmentId = d.DepartmenId,
                    DepartmentName = d.DepartmentName,
                    DepartmentColor = d.DepartmentColor,
                    IsActive = d.Isactive,
                    CreatedDate = d.CreatedDate,
                    EnterpriseId = d.EnterpriseId,
                    EnterpriseName = e.EnterpriseName
                };

            switch (request.SortColumn?.ToLowerInvariant())
            {
                case "departmentname":
                    query = request.SortDirection?.Equals("DESC", StringComparison.OrdinalIgnoreCase) == true
                        ? query.OrderByDescending(x => x.DepartmentName)
                        : query.OrderBy(x => x.DepartmentName);
                    break;
                case "departmentcolor":
                    query = request.SortDirection?.Equals("DESC", StringComparison.OrdinalIgnoreCase) == true
                        ? query.OrderByDescending(x => x.DepartmentColor)
                        : query.OrderBy(x => x.DepartmentColor);
                    break;
                case "createddate":
                    query = request.SortDirection?.Equals("DESC", StringComparison.OrdinalIgnoreCase) == true
                        ? query.OrderByDescending(x => x.CreatedDate)
                        : query.OrderBy(x => x.CreatedDate);
                    break;
                case "isactive":
                    query = request.SortDirection?.Equals("DESC", StringComparison.OrdinalIgnoreCase) == true
                        ? query.OrderByDescending(x => x.IsActive)
                        : query.OrderBy(x => x.IsActive);
                    break;
                case "enterprisename":
                    query = request.SortDirection?.Equals("DESC", StringComparison.OrdinalIgnoreCase) == true
                        ? query.OrderByDescending(x => x.EnterpriseName)
                        : query.OrderBy(x => x.EnterpriseName);
                    break;
                default:
                    query = query.OrderBy(x => x.DepartmentName);
                    break;
            }

            var departments = await query.ToListAsync();
            var usage = await GetDepartmentUsage(departments.Select(x => x.DepartmentId));
            foreach (var department in departments)
            {
                var item = usage[department.DepartmentId];
                department.TotalStorageBytes = item.Item1;
                department.TotalStorageMB = ToMegabytes(item.Item1);
                department.DocumentCount = item.Item2;
            }
            return departments;
        }

        public async Task<bool> CreateDepartment(Department model)
        {
            if (model == null) return false;

            try
            {
                var enterpriseIsActive = await _db.EnterPrise.AnyAsync(
                    x => x.EnterPriseID == model.EnterpriseId && x.IsActive == 1);
                if (!enterpriseIsActive) return false;

                var department = new Department
                {
                    EnterpriseId = model.EnterpriseId,
                    DepartmentName = model.DepartmentName,
                    DepartmentColor = model.DepartmentColor,
                    Isactive = model.Isactive,
                    CreatedDate = DateTimeOffset.UtcNow
                };

                _db.Department.Add(department);
                await _db.SaveChangesAsync();
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
