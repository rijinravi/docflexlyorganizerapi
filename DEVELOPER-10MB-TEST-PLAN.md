# DocFlexly Developer Test Plan (Development only)

- Plan code: `DEV10MB`
- Display name: Developer Test
- Capacity: 10 MB (10 * 1024 * 1024 bytes)
- Price: INR 1.00 (100 paise)
- Billing period: same 30-day period as existing subscriptions
- Payment: existing Razorpay order creation, checkout, signature verification, and payment lookup.

## Enable it locally

1. Set the API environment to `Development` (for example, Visual Studio launch profile `ASPNETCORE_ENVIRONMENT=Development`). The API only includes `DEV10MB` in `GET /api/subscriptions/plans` in this environment.
2. Configure Razorpay **test-mode** KeyId, KeySecret and WebhookSecret through User Secrets or environment variables. Do not use live keys for this plan.
3. Run `Database/DocFlexly-Subscriptions.sql` against the development database. It adds `StorageMb` and `PendingStorageMb` columns idempotently.
4. Run the Angular app with its development environment (`environment.production === false`). The plan picker displays the plan returned by the API.
5. Complete the existing email OTP flow, choose Developer Test, pay INR 1.00 in Razorpay test mode, verify the payment, submit an enterprise request, and approve it as Product Admin.
6. Upload documents until the enterprise reaches 10 MB. An upload that would exceed the quota returns HTTP 413 with code `storage_quota_exceeded`.

## Production safeguards

- In any non-Development API environment, `DEV10MB` is omitted from the plan list and `create-order` rejects the plan code.
- The Angular production build should use an environment file with `production: true`, which hides the development-only notice. The API remains the authoritative safeguard.
- The API settings files in this source package contain placeholders for secrets. Configure local credentials outside source control.
