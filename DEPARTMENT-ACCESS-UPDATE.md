DocFlexly customer/product administration split

1. Product administration remains restricted to active accounts with IsSuperAdmin=true.
2. IsSpecialUser is no longer used by the Angular header to expose the product-admin navigation. Special-user accounts are treated as customer users unless they are also IsSuperAdmin.
3. Customer-side department assignment changes are allowed only when the authenticated caller and target user are both actively linked to the enterprise that owns the department.
4. Department assignments are deactivated (soft-unlinked), not deleted. Re-linking an existing assignment reactivates it.
5. Product Super Admin retains global assignment access.

No schema migration is required for these changes. Existing department creation requests and their approval flow are retained; this change does not auto-approve a department request or create an unapproved department.

Deployment/testing:
- Build the API in Visual Studio 2019 and resolve any environment-specific package/build issues.
- Build the Angular application using the full project workspace (the supplied archive contains src only).
- Test as a customer linked to Enterprise A: link/unlink a user who is also linked to Enterprise A; verify a user not linked to A is forbidden.
- Test as a product admin (IsSuperAdmin=true): verify global management still works.
- Test a legacy IsSpecialUser-only account: it must not see product-admin analytics/approval/enterprise-manager navigation.
