# DocFlexly subscriptions - initial integration

## Included
- Public plan list (5/10/15 GB), email availability check plus 10-minute email OTP, Razorpay order creation and server-side signature + payment status verification.
- Paid customer enterprise request.
- Special-user approval endpoints for enterprise and department requests.
- Enterprise approval creates an inactive owner login and sends a 24-hour password-setup link using configured SMTP.
- Authenticated enterprise owner can request departments; admin approval creates the department and membership.
- SQL schema script at `Database/DocFlexly-Subscriptions.sql`.

## Important billing scope
This initial implementation collects a monthly plan fee as a one-time Razorpay Order and records a 30-day service period. It does NOT yet create Razorpay recurring Subscriptions / auto-debit mandates. Renewal checkout, cancellation, refunds, GST invoices and dunning need a separate billing lifecycle before production.

## Configuration
Set these values using environment variables or ASP.NET Core User Secrets, never commit live secrets:
- `Razorpay__KeyId`
- `Razorpay__KeySecret`
- `Razorpay__WebhookSecret` (configure webhook URL `/api/subscriptions/razorpay-webhook`, events `payment.captured` and `order.paid`)
- `Email__SmtpHost`, `Email__SmtpPort`, `Email__EnableSsl`, `Email__From`, `Email__Username`, `Email__Password`, `Email__FrontendBaseUrl`

Use Razorpay Test Mode credentials first. Razorpay Key Secret must remain server-side.

## SQL
Back up the database and execute `Database/DocFlexly-Subscriptions.sql` in the same database referenced by `ConnectionStrings:ConnStr`.

## Endpoints
- GET `api/subscriptions/plans`
- POST `api/subscriptions/check-email`
- POST `api/subscriptions/send-email-otp` and `api/subscriptions/verify-email-otp`
- POST `api/subscriptions/create-order`
- POST `api/subscriptions/verify-payment`
- POST `api/subscriptions/enterprise-request`
- POST `api/subscriptions/department-request` (JWT)
- GET `api/subscriptions/my-requests` and `api/subscriptions/my-enterprises` (JWT)
- GET `api/subscriptions/admin/enterprise-requests` (special user)
- POST `api/subscriptions/admin/enterprise-requests/{id}/approve|reject|resend-activation` (special user)
- GET `api/subscriptions/admin/department-requests` (special user)
- POST `api/subscriptions/admin/department-requests/{id}/approve|reject` (special user)
- POST `api/subscriptions/activate-account`

## Storage quota
The first upload enforcement checks the active subscription for the department's enterprise and blocks uploads that would exceed its configured GB limit or whose 30-day period has expired. This does not yet gate all read/search APIs after expiry.

## Before production
- Add endpoint rate limiting / abuse protection for public email and payment endpoints.
- Add durable webhook inbox + Razorpay webhook signature verification and reconciliation.
- Add recurring Razorpay Subscriptions if automatic renewal is required.
- Add idempotency/concurrency handling and payment refund/cancellation lifecycle.
- Review SMTP delivery, domain SPF/DKIM/DMARC, HTTPS, secrets vault, and privacy/terms/refund disclosures.
- Review current EF schema and actual LoginAccount/EnterPrise column constraints against the SQL script.
- Do not expose activation tokens or Razorpay secrets in logs.
- Test with Razorpay Test Mode and a staging domain before live payments.


Developer test plan (Development environment only): `DEV10MB` provides 10 MB for INR 1.00 (100 paise) through the existing Razorpay order and payment verification flow. The API exposes and accepts this plan only when ASPNETCORE_ENVIRONMENT is Development. Run the updated SQL script to add CustomerSubscriptions.StorageMb before testing.
