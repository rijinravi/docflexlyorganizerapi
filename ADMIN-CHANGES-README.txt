DocFlexly Administration API patch

Target: EnterpriseContentOrganizerAPI (.NET Core 3.1)

Install:
1. Copy Controllers/AdminController.cs into your API project's Controllers folder.
2. No Startup.cs service registration is required; MVC discovers controllers automatically.
3. Rebuild and test with a JWT from Loginaccount/Authenticate.
4. The authenticated account must have LoginAccount.IsActive = 1 and IsSpecialUser = 1.

Routes (all require JWT and administrator status):
GET    /Admin/Enterprises
POST   /Admin/Enterprises
PUT    /Admin/Enterprises/{id}
GET    /Admin/Departments?enterpriseId={id}
POST   /Admin/Departments
PUT    /Admin/Departments/{id}
GET    /Admin/Users
GET    /Admin/EnterpriseUsers/{enterpriseId}
POST   /Admin/EnterpriseUsers       body: { "LoginAccountID": 1, "EnterpriseID": 2 }
DELETE /Admin/EnterpriseUsers/{enterpriseId}/{userId}
GET    /Admin/DepartmentUsers/{departmentId}
POST   /Admin/DepartmentUsers       body: { "LoginAccountID": 1, "DepartmentID": 3 }
DELETE /Admin/DepartmentUsers/{departmentId}/{userId}

Assignment behavior:
- Link operations reactivate an existing association rather than inserting duplicates.
- Linking a department user also links that user to the department's enterprise.
- Unlinking enterprise membership also deactivates that user's department memberships in that enterprise.
- Unlinking a department only deactivates that department association.
- User responses intentionally omit Password.

Build verification:
The current execution environment did not have the .NET SDK installed, so this patch has not been compiled here.


ROLE SEPARATION UPDATE
- IsSpecialUser is the approval role (enterprise/department request review and search analytics).
- IsSuperAdmin is the organisation-management role (enterprise/department CRUD and user linking/unlinking).
- Run Database/LoginAccount-SuperAdmin-Migration.sql before deploying this API.
- The migration defaults all existing accounts to IsSuperAdmin = 0. Explicitly grant IsSuperAdmin = 1 to the designated Super Admin account using the commented SQL statement.
- Existing special users remain special users and do not automatically gain organisation-management access.
