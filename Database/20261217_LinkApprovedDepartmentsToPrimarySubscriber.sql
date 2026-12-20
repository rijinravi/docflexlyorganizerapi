/*
    DocFlexy: Backfill primary-subscriber access to already-approved departments.

    Run once against the DocFlexy database after taking a backup.
    This script only processes approved department requests and does not delete
    or alter documents, departments, or existing active assignments.
*/
SET NOCOUNT ON;
BEGIN TRANSACTION;

;WITH ApprovedDepartmentOwners AS
(
    SELECT DISTINCT
        d.DepartmenId,
        d.EnterpriseId,
        ownerAccount.LoginAccountID AS OwnerLoginAccountID
    FROM dbo.DepartmentCreationRequests AS request
    INNER JOIN dbo.Department AS d
        ON d.DepartmenId = request.DepartmentId
       AND d.EnterpriseId = request.EnterpriseId
    INNER JOIN dbo.CustomerSubscriptions AS subscription
        ON subscription.EnterpriseId = request.EnterpriseId
       AND subscription.Status IN ('Active', 'GracePeriod', 'Expired')
    INNER JOIN dbo.LoginAccount AS ownerAccount
        ON LOWER(LTRIM(RTRIM(ownerAccount.EmailAddress))) = LOWER(LTRIM(RTRIM(subscription.Email)))
       AND ownerAccount.IsActive = 1
    WHERE request.Status = 'Approved'
      AND request.DepartmentId IS NOT NULL
      AND d.Isactive = 1
),
MissingEnterpriseMembership AS
(
    SELECT DISTINCT OwnerLoginAccountID, EnterpriseId
    FROM ApprovedDepartmentOwners
)
UPDATE enterpriseLink
SET IsActive = 1
FROM dbo.LoginAccountEnterPrise AS enterpriseLink
INNER JOIN MissingEnterpriseMembership AS expected
    ON expected.OwnerLoginAccountID = enterpriseLink.LoginAccountID
   AND expected.EnterpriseId = enterpriseLink.EnterPriseID
WHERE ISNULL(enterpriseLink.IsActive, 0) <> 1;

;WITH ApprovedDepartmentOwners AS
(
    SELECT DISTINCT
        d.DepartmenId,
        d.EnterpriseId,
        ownerAccount.LoginAccountID AS OwnerLoginAccountID
    FROM dbo.DepartmentCreationRequests AS request
    INNER JOIN dbo.Department AS d
        ON d.DepartmenId = request.DepartmentId
       AND d.EnterpriseId = request.EnterpriseId
    INNER JOIN dbo.CustomerSubscriptions AS subscription
        ON subscription.EnterpriseId = request.EnterpriseId
       AND subscription.Status IN ('Active', 'GracePeriod', 'Expired')
    INNER JOIN dbo.LoginAccount AS ownerAccount
        ON LOWER(LTRIM(RTRIM(ownerAccount.EmailAddress))) = LOWER(LTRIM(RTRIM(subscription.Email)))
       AND ownerAccount.IsActive = 1
    WHERE request.Status = 'Approved'
      AND request.DepartmentId IS NOT NULL
      AND d.Isactive = 1
)
UPDATE departmentLink
SET IsActive = 1
FROM dbo.LoginAccountDepartment AS departmentLink
INNER JOIN ApprovedDepartmentOwners AS expected
    ON expected.OwnerLoginAccountID = departmentLink.LoginAccountID
   AND expected.DepartmenId = departmentLink.DepartmentID
WHERE ISNULL(departmentLink.IsActive, 0) <> 1;

;WITH ApprovedDepartmentOwners AS
(
    SELECT DISTINCT
        d.DepartmenId,
        d.EnterpriseId,
        ownerAccount.LoginAccountID AS OwnerLoginAccountID
    FROM dbo.DepartmentCreationRequests AS request
    INNER JOIN dbo.Department AS d
        ON d.DepartmenId = request.DepartmentId
       AND d.EnterpriseId = request.EnterpriseId
    INNER JOIN dbo.CustomerSubscriptions AS subscription
        ON subscription.EnterpriseId = request.EnterpriseId
       AND subscription.Status IN ('Active', 'GracePeriod', 'Expired')
    INNER JOIN dbo.LoginAccount AS ownerAccount
        ON LOWER(LTRIM(RTRIM(ownerAccount.EmailAddress))) = LOWER(LTRIM(RTRIM(subscription.Email)))
       AND ownerAccount.IsActive = 1
    WHERE request.Status = 'Approved'
      AND request.DepartmentId IS NOT NULL
      AND d.Isactive = 1
)
INSERT INTO dbo.LoginAccountEnterPrise (LoginAccountID, EnterPriseID, IsActive)
SELECT expected.OwnerLoginAccountID, expected.EnterpriseId, 1
FROM ApprovedDepartmentOwners AS expected
WHERE NOT EXISTS
(
    SELECT 1
    FROM dbo.LoginAccountEnterPrise AS existing
    WHERE existing.LoginAccountID = expected.OwnerLoginAccountID
      AND existing.EnterPriseID = expected.EnterpriseId
);

;WITH ApprovedDepartmentOwners AS
(
    SELECT DISTINCT
        d.DepartmenId,
        d.EnterpriseId,
        ownerAccount.LoginAccountID AS OwnerLoginAccountID
    FROM dbo.DepartmentCreationRequests AS request
    INNER JOIN dbo.Department AS d
        ON d.DepartmenId = request.DepartmentId
       AND d.EnterpriseId = request.EnterpriseId
    INNER JOIN dbo.CustomerSubscriptions AS subscription
        ON subscription.EnterpriseId = request.EnterpriseId
       AND subscription.Status IN ('Active', 'GracePeriod', 'Expired')
    INNER JOIN dbo.LoginAccount AS ownerAccount
        ON LOWER(LTRIM(RTRIM(ownerAccount.EmailAddress))) = LOWER(LTRIM(RTRIM(subscription.Email)))
       AND ownerAccount.IsActive = 1
    WHERE request.Status = 'Approved'
      AND request.DepartmentId IS NOT NULL
      AND d.Isactive = 1
)
INSERT INTO dbo.LoginAccountDepartment (LoginAccountID, DepartmentID, IsActive)
SELECT expected.OwnerLoginAccountID, expected.DepartmenId, 1
FROM ApprovedDepartmentOwners AS expected
WHERE NOT EXISTS
(
    SELECT 1
    FROM dbo.LoginAccountDepartment AS existing
    WHERE existing.LoginAccountID = expected.OwnerLoginAccountID
      AND existing.DepartmentID = expected.DepartmenId
);

COMMIT TRANSACTION;

-- Review the resulting active owner assignments.
SELECT
    enterprise.EnterpriseName,
    department.DepartmenId AS DepartmentId,
    department.DepartmentName,
    ownerAccount.EmailAddress AS SubscriberEmail,
    departmentLink.IsActive AS SubscriberDepartmentAccess
FROM dbo.DepartmentCreationRequests AS request
INNER JOIN dbo.Department AS department ON department.DepartmenId = request.DepartmentId
INNER JOIN dbo.EnterPrise AS enterprise ON enterprise.EnterPriseID = department.EnterpriseId
INNER JOIN dbo.CustomerSubscriptions AS subscription ON subscription.EnterpriseId = request.EnterpriseId
    AND subscription.Status IN ('Active', 'GracePeriod', 'Expired')
INNER JOIN dbo.LoginAccount AS ownerAccount ON LOWER(LTRIM(RTRIM(ownerAccount.EmailAddress))) = LOWER(LTRIM(RTRIM(subscription.Email)))
LEFT JOIN dbo.LoginAccountDepartment AS departmentLink ON departmentLink.LoginAccountID = ownerAccount.LoginAccountID
    AND departmentLink.DepartmentID = department.DepartmenId
WHERE request.Status = 'Approved'
ORDER BY enterprise.EnterpriseName, department.DepartmentName;
