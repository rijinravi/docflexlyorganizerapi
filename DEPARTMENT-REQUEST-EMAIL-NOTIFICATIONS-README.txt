DocFlexly - Department Request Email Notifications
=================================================

Changes in SubscriptionController.cs

1. When a department request is submitted:
   - The primary subscriber (subscription email for the enterprise) receives a notification.
   - The requesting user receives a submission confirmation.
2. When Product Admin approves a request:
   - The primary subscriber and requesting user receive an approval notification.
   - The email states that the department is available in the enterprise workspace.
3. When Product Admin rejects a request:
   - The primary subscriber and requesting user receive a status notification.
   - Review comments are included when supplied.
4. Email delivery failure does not undo a saved request, approval, or rejection.
   API responses include emailSent so the UI/logs can distinguish delivery failure.
5. Uses the existing MailKit SMTP configuration:
   Email:SmtpHost, Email:SmtpPort, Email:From, Email:Username, Email:Password.
   Email:FrontendBaseUrl remains unchanged.

Also fixed RemoveTeamMember:
- The existing multi-step deletion is now executed inside EF Core's
  Database.CreateExecutionStrategy().ExecuteAsync callback, allowing it to work
  with SQL Server retry-on-failure configuration while retaining the transaction.

Deployment:
- No Angular changes are required for these notifications.
- No database migration is required.
- Ensure SMTP settings are configured on the API host.
- Build the API in Visual Studio before deployment.
- Test request, approval, and rejection using a test mailbox.
- Check API logs and the emailSent response if delivery fails.

Note:
The .NET SDK is not installed in this working environment, so a .NET build
could not be run here. The source archive has been repackaged and inspected.
