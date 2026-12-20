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
    public interface IVedioService
    {
        Task<List<EnterPriseMeetingResponse>> GetMeetings(long EnterpriseID);
     
    }
    #endregion

    #region "Methods"
    public class VedioService : IVedioService
    {
        private readonly DataDbContext _DbContext;

        public VedioService(DataDbContext DbContext)
        {
            _DbContext = DbContext;

        }
        public async Task<List<EnterPriseMeetingResponse>> GetMeetings(long EnterpriseID)
        {
            var meetings = await _DbContext.EnterPriseMeeting.Where(x => x.IsAvailable && x.EnterPriseId== EnterpriseID).OrderByDescending(x => x.MeetingDate).ToListAsync();
       
            if (meetings == null)
            {
                return null;
            }
            else
            {
                List<EnterPriseMeetingResponse> responses = new List<EnterPriseMeetingResponse>();
                foreach (EnterPriseMeeting meeting in meetings)

                {

                    EnterPriseMeetingResponse response = new EnterPriseMeetingResponse();

                    response.Id = meeting.Id;
                    response.EnterPriseId = meeting.EnterPriseId;
                    response.Title = meeting.Title;
                    response.Description = meeting.Description;
                    response.VideoUrl = meeting.VideoUrl;
                    response.IsAvailable = meeting.IsAvailable;
                    response.MeetingDate = meeting.MeetingDate;

                    responses.Add(response);
                }

                return responses;

            }
         
        }
   
    }

    #endregion
}
