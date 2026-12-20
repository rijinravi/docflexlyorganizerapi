using Microsoft.AspNetCore.Http;
using System;

namespace EnterpriseContentOrganizerAPI.Models
{
    public class FileUploadRequest
    {
        public string FileTitle { get; set; }

        public IFormFile File { get; set; }

        public long DepartmentId { get; set; }

        public long Createdby { get; set; }

        public int FileStatus { get; set; }
    }
}