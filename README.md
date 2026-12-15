# Account Requests — Jellyfin plugin

Self-service account requests for Jellyfin 12.4.

People open the request form, pick their own username and password, and submit.
The password is encrypted at rest while the request waits. An administrator opens
the review page, sees the submitted username and password, and approves or rejects
with one click. Approving creates the Jellyfin user with that exact password.

## URLs

- Request form: `http://<server>:8096/AccountRequests/Register`
- Admin review: `http://<server>:8096/AccountRequests/Admin`
- Dashboard: **Dashboard → Plugins → Account Requests** (the config page redirects
  to the admin review page)

A **Request an account** button is also added to the normal Jellyfin sign-in
screen, under the Forgot Password button. The plugin injects it through the
**File Transformation** plugin, so it survives Jellyfin web updates and no
Jellyfin files are edited. If File Transformation is removed, the button
disappears; the direct URLs above keep working.

## Admin page sign-in

The admin page uses the Jellyfin session already stored in the browser
(`localStorage.jellyfin_credentials`). Sign in to Jellyfin as an administrator in
the same browser, then open the page.

If you open the page from a browser that is not signed in, it shows a field where
you can paste an API key (create one under **Dashboard → API Keys**). The key is
kept in `sessionStorage` for that tab only.

## What the buttons do

| Action  | Effect |
|---------|--------|
| Approve | Creates the Jellyfin user and sets the requested password. |
| Reject  | Marks the request rejected; the optional reason is shown to the requester. |
| Delete  | Removes the request record. It does **not** delete an already-created Jellyfin user. |

New users receive Jellyfin's normal default policy: not an administrator, all
libraries and devices enabled, playback/transcoding/downloads allowed, and hidden
from the login screen (`IsHidden = true`). You can adjust that in the user's
profile afterwards.

## Security notes

- Pending passwords are stored AES-GCM encrypted in
  `/var/lib/jellyfin/plugins/Jellyfin.Plugin.AccountRequests/requests.json`.
  The key is in `secret.key` (mode 0600) in the same folder. They are decrypted
  only for the admin API and the admin page.
- The admin API is protected by Jellyfin's `RequiresElevation` policy.
- The password stays visible in the request history until you delete the request.
- If the request form is reachable from the internet, serve Jellyfin over HTTPS:
  the submitted password travels in the request body.
- The public form has a honeypot field, per-IP rate limiting (5 submissions per
  10 minutes), a pending-request cap, and duplicate-username checks. Every account
  still needs explicit admin approval.

## Settings

Editable on the admin page:

- Accept new requests (on/off)
- Welcome message shown on the request form
- Minimum password length (6–64)
- Maximum number of pending requests (1–1000)

Settings are saved to
`/var/lib/jellyfin/plugins/configurations/Jellyfin.Plugin.AccountRequests.xml`.

## Build and reinstall

```bash
cd ~/Downloads/jellyfin-plugin-account-requests
./install.sh
```

`install.sh` builds with `dotnet build -c Release`, copies the DLL and `meta.json`
to `/var/lib/jellyfin/plugins/AccountRequests_1.3.0.0/`, fixes ownership, and
restarts Jellyfin.

## Layout

```
Jellyfin.Plugin.AccountRequests/
  Plugin.cs                         plugin entry point + embedded config page
  Configuration/PluginConfiguration.cs
  Startup/LoginButtonRegistrationTask.cs  re-registers the index.html patch each start
  Startup/LoginButtonPatcher.cs     inserts the login button script tag
  Storage/SecretBox.cs              AES-GCM encryption for pending passwords
  Storage/RequestStore.cs           JSON request store (0600, atomic writes)
  Api/AccountRequestsController.cs  public form API + elevated admin API
  Web/register.html                 public request page
  Web/admin.html                    admin review page
  Web/configPage.html               dashboard config page (redirects to admin)
  Web/login-button.js               injects the button on the sign-in screen
  Web/StaticPages.cs
meta.json                           Jellyfin plugin manifest
install.sh                          build + deploy + restart
```

## Version

1.3.0.0 — plugin id `b7f3c2a1-9d4e-4f6a-8b2c-1e5d7a9c3f40`
