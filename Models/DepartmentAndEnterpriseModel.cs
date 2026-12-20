namespace EnterpriseContentOrganizerAPI.Models
{
    public class DepartmentAndEnterpriseModel
    {
        public long EnterpriseId { get; set; }

        public string SortColumn { get; set; }
        public string SortDirection { get; set; } = "ASC";

    }
}
