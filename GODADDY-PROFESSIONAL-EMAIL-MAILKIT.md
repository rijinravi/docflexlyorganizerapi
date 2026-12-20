# DocFlexly – GoDaddy Professional Email with MailKit

## SMTP configuration

This update configures GoDaddy Professional Email (Titan) with:
- Host: `smtpout.secureserver.net`
- Port: `465`
- TLS: implicit SSL (`SecureSocketOptions.SslOnConnect`)
- From / username: `info@rijintech.in`

The mailbox password is intentionally blank in appsettings. Configure it outside source control.

### Local development (PowerShell)

Run from the API project folder:

```powershell
dotnet user-secrets init
dotnet user-secrets set "Email:Password" "YOUR_INFO_MAILBOX_PASSWORD"
dotnet user-secrets set "Email:FrontendBaseUrl" "http://localhost:4200"
```

The frontend URL used in activation links should be `https://docflexly.com` in production.

### IIS / production

Set environment variables on the API application:
- `Email__SmtpHost=smtpout.secureserver.net`
- `Email__SmtpPort=465`
- `Email__EnableSsl=true`
- `Email__From=info@rijintech.in`
- `Email__Username=info@rijintech.in`
- `Email__Password=<mailbox password>`
- `Email__FrontendBaseUrl=https://docflexly.com`

Recycle the application pool after changing environment variables. Do not place the mailbox password in Angular, appsettings committed to source control, or logs.

## Test OTP delivery

1. Confirm `info@rijintech.in` can sign in to GoDaddy Professional Email webmail.
2. Confirm the mailbox password is correct by signing in to webmail.
3. Run `dotnet restore` and start the API.
4. Open DocFlexly's Subscribe page, enter an email address you can access, then click **Validate email**.
5. The Angular page first calls `check-email`, then `send-email-otp`. Enter the received code and click **Verify code**.
6. Check Inbox and Spam/Junk. Use **Resend code** if required.
7. If the API returns HTTP 503, inspect the API logs for the underlying SMTP authentication, SMTP rejection, DNS, connection, or TLS error.

The API returns 503 when email delivery fails; it does not claim the OTP was sent. The OTP is stored hashed and expires after 10 minutes.

## Network requirements

The API server (not the user's browser) must be able to resolve `smtpout.secureserver.net` and make outbound TCP connections to port 465. Some hosting providers block outbound SMTP. If connection attempts time out, ask the host to allow outbound SMTP or use the provider's supported relay.

## Security

The source archive contained credential-like values in appsettings. This updated package replaces the connection string, JWT secrets and Razorpay secrets with placeholders and removes the SMTP password. Restore the actual values through User Secrets/environment variables. Rotate any real credentials that were previously committed or shared.
