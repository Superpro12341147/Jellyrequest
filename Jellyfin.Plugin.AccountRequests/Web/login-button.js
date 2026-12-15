/* Account Requests browser helper.
   - Adds a "Request an account" button to the Jellyfin sign-in screen.
   - Routes "Forgot Password" to the password change request form.
   - On the profile page, replaces the built-in password form with a request
     that lets the user choose a new password for an administrator to approve. */
(function () {
    'use strict';

    var BUTTON_ID = 'accountRequestsLoginButton';
    var PANEL_ID = 'acctreqPwPanel';
    var OVERLAY_ID = 'acctreqPwOverlay';
    var STYLE_ID = 'acctreqPwStyle';

    var baseUrl = '';
    var registerUrl = '';
    var forgotUrl = '';
    var apiPrefix = '';
    var passwordHelp = window.__accountRequestsPasswordHelp !== false;
    var minPasswordLength = Number(window.__accountRequestsMinPasswordLength) || 8;

    var busy = false;

    function computeBaseUrl() {
        var script = document.currentScript;
        if (script && script.src) {
            var match = script.src.match(/^(.*?)\/AccountRequests\/api\/login-button\.js/);
            if (match) {
                return match[1];
            }
        }

        var path = window.location.pathname;
        var webIndex = path.indexOf('/web/');
        if (webIndex >= 0) {
            return path.substring(0, webIndex);
        }

        return '';
    }

    function createButton() {
        var button = document.createElement('button');
        button.id = BUTTON_ID;
        button.type = 'button';
        button.setAttribute('is', 'emby-button');
        button.className = 'raised block accountRequestButton';

        var label = document.createElement('span');
        label.textContent = 'Request an account';
        button.appendChild(label);

        button.addEventListener('click', function () {
            window.location.href = registerUrl;
        });

        return button;
    }

    function updateLogin() {
        var page = document.getElementById('loginPage');
        var existing = document.getElementById(BUTTON_ID);

        if (!page) {
            if (existing) {
                existing.remove();
            }
            return;
        }

        if (existing && page.contains(existing)) {
            return;
        }

        if (existing) {
            existing.remove();
        }

        var button = createButton();
        var anchor = page.querySelector('.btnForgotPassword');
        var container = page.querySelector('.readOnlyContent');

        if (anchor && anchor.parentNode) {
            anchor.parentNode.insertBefore(button, anchor.nextSibling);
        } else if (container) {
            container.appendChild(button);
        } else {
            var form = page.querySelector('.manualLoginForm');
            if (form) {
                form.appendChild(button);
            }
        }
    }

    // -------------------------------------------------------------- password UI

    function currentUserId() {
        try {
            if (window.ApiClient && typeof window.ApiClient.getCurrentUserId === 'function') {
                var id = window.ApiClient.getCurrentUserId();
                if (id) {
                    return String(id);
                }
            }
        } catch (e) { /* ignore */ }

        try {
            var raw = localStorage.getItem('jellyfin_credentials');
            if (raw) {
                var obj = JSON.parse(raw);
                var servers = obj.Servers || obj.servers || [];
                for (var i = 0; i < servers.length; i++) {
                    if (servers[i] && servers[i].UserId) {
                        return String(servers[i].UserId);
                    }
                }
            }
        } catch (e2) { /* ignore */ }

        return '';
    }

    function accessToken() {
        try {
            if (window.ApiClient && typeof window.ApiClient.accessToken === 'function') {
                var token = window.ApiClient.accessToken();
                if (token) {
                    return token;
                }
            }
        } catch (e) { /* ignore */ }

        try {
            var raw = localStorage.getItem('jellyfin_credentials');
            if (raw) {
                var obj = JSON.parse(raw);
                var servers = obj.Servers || obj.servers || [];
                for (var i = 0; i < servers.length; i++) {
                    if (servers[i] && servers[i].AccessToken) {
                        return servers[i].AccessToken;
                    }
                }
            }
        } catch (e2) { /* ignore */ }

        return '';
    }

    function apiRequest(path, options) {
        options = options || {};
        var headers = { Accept: 'application/json' };
        var token = accessToken();
        if (token) {
            headers.Authorization = 'MediaBrowser Token="' + token + '"';
        }
        if (options.body !== undefined) {
            headers['Content-Type'] = 'application/json';
        }

        return fetch(apiPrefix + path, {
            method: options.method || 'GET',
            headers: headers,
            body: options.body !== undefined ? JSON.stringify(options.body) : undefined,
            cache: 'no-store',
            credentials: 'same-origin'
        }).then(function (response) {
            return response.text().then(function (text) {
                var data = null;
                if (text) {
                    try { data = JSON.parse(text); } catch (e) { data = null; }
                }
                if (!response.ok) {
                    var error = new Error((data && data.message) || ('Request failed (' + response.status + ')'));
                    error.status = response.status;
                    throw error;
                }
                return data;
            });
        });
    }

    function installStyles() {
        if (document.getElementById(STYLE_ID)) {
            return;
        }

        var style = document.createElement('style');
        style.id = STYLE_ID;
        style.textContent = [
            '#' + PANEL_ID + '{margin:0 auto 1.8em;max-width:640px;padding:16px 18px;border-radius:12px;background:rgba(127,127,127,.08);border:1px solid rgba(127,127,127,.25);display:flex;flex-direction:column;gap:10px;align-items:flex-start;text-align:left}',
            '#' + PANEL_ID + ' .acctreq-title{font-size:1.05em;font-weight:600;margin:0}',
            '#' + PANEL_ID + ' .acctreq-status{font-size:.92em;line-height:1.45;opacity:.9;margin:0;white-space:pre-wrap}',
            '#' + PANEL_ID + ' .acctreq-status.is-pending{color:#a06400}',
            '#' + PANEL_ID + ' .acctreq-status.is-approved{color:#1f7a3a}',
            '#' + PANEL_ID + ' .acctreq-status.is-rejected{color:#b42318}',
            '#' + PANEL_ID + ' .acctreq-hint{font-size:.82em;line-height:1.45;opacity:.7;margin:0}',
            '#' + OVERLAY_ID + '{position:fixed;inset:0;z-index:100000;background:rgba(0,0,0,.6);display:flex;align-items:center;justify-content:center;padding:18px}',
            '#' + OVERLAY_ID + '[hidden]{display:none}',
            '#' + OVERLAY_ID + ' .acctreq-dialog{width:min(440px,94vw);max-height:92vh;overflow:auto;background:#fff;color:#17191c;border-radius:14px;padding:20px;box-shadow:0 24px 60px rgba(0,0,0,.4);text-align:left}',
            '@media (prefers-color-scheme:dark){#' + OVERLAY_ID + ' .acctreq-dialog{background:#1b1e24;color:#e9ebef}}',
            '#' + OVERLAY_ID + ' h2{font-size:1.1em;margin:0 0 14px}',
            '#' + OVERLAY_ID + ' label{display:block;font-size:.85em;font-weight:600;margin:12px 0 6px}',
            '#' + OVERLAY_ID + ' input,#' + OVERLAY_ID + ' textarea{width:100%;font:inherit;font-size:16px;color:inherit;background:rgba(127,127,127,.10);border:1px solid rgba(127,127,127,.4);border-radius:9px;padding:10px;box-sizing:border-box}',
            '#' + OVERLAY_ID + ' textarea{min-height:64px;resize:vertical}',
            '#' + OVERLAY_ID + ' .acctreq-error{margin-top:10px;color:#b42318;font-size:.88em;line-height:1.4;white-space:pre-wrap}',
            '#' + OVERLAY_ID + ' .acctreq-actions{display:flex;gap:10px;justify-content:flex-end;margin-top:16px;flex-wrap:wrap}',
            '#' + OVERLAY_ID + ' button{font:inherit;font-size:1em;min-height:42px;padding:9px 16px;border-radius:9px;border:1px solid rgba(127,127,127,.5);background:transparent;color:inherit;cursor:pointer}',
            '#' + OVERLAY_ID + ' button.primary{background:#7a35b5;border-color:#7a35b5;color:#fff;font-weight:600}',
            '#' + OVERLAY_ID + ' button[disabled]{opacity:.5;cursor:default}',
            '@media (max-width:480px){#' + OVERLAY_ID + ' .acctreq-actions{flex-direction:column-reverse}#' + OVERLAY_ID + ' .acctreq-actions button{width:100%}}'
        ].join('\n');
        document.head.appendChild(style);
    }

    function ensureOverlay() {
        installStyles();
        var overlay = document.getElementById(OVERLAY_ID);
        if (overlay) {
            return overlay;
        }

        overlay = document.createElement('div');
        overlay.id = OVERLAY_ID;
        overlay.hidden = true;
        overlay.innerHTML = [
            '<div class="acctreq-dialog" role="dialog" aria-modal="true" aria-labelledby="acctreqPwHeading">',
            '  <h2 id="acctreqPwHeading">Request a password change</h2>',
            '  <label for="acctreqPwNew">New password</label>',
            '  <input id="acctreqPwNew" type="password" autocomplete="new-password" maxlength="128">',
            '  <label for="acctreqPwConfirm">Confirm new password</label>',
            '  <input id="acctreqPwConfirm" type="password" autocomplete="new-password" maxlength="128">',
            '  <label for="acctreqPwNote">Note to the administrator (optional)</label>',
            '  <textarea id="acctreqPwNote" maxlength="500" rows="2"></textarea>',
            '  <div class="acctreq-error" id="acctreqPwError" hidden></div>',
            '  <div class="acctreq-actions">',
            '    <button type="button" id="acctreqPwCancel">Cancel</button>',
            '    <button type="button" class="primary" id="acctreqPwSend">Send request</button>',
            '  </div>',
            '</div>'
        ].join('\n');
        document.body.appendChild(overlay);

        overlay.querySelector('#acctreqPwCancel').addEventListener('click', closeOverlay);
        overlay.addEventListener('click', function (event) {
            if (event.target === overlay) {
                closeOverlay();
            }
        });
        overlay.querySelector('#acctreqPwSend').addEventListener('click', sendRequest);
        overlay.querySelector('#acctreqPwConfirm').addEventListener('keydown', function (event) {
            if (event.key === 'Enter') {
                event.preventDefault();
                sendRequest();
            }
        });

        return overlay;
    }

    function setStatus(text, cls) {
        var el = document.getElementById('acctreqPwStatus');
        if (!el) {
            return;
        }
        el.textContent = text;
        el.className = 'acctreq-status' + (cls ? ' is-' + cls : '');
    }

    function describeStatus(data) {
        if (!data || !data.status || data.status === 'none') {
            return { text: 'No password change request is waiting.', cls: '' };
        }
        if (data.status === 'pending') {
            return { text: 'Waiting for an administrator to approve the password you chose.', cls: 'pending' };
        }
        if (data.status === 'resolved') {
            return { text: 'Your new password is active. Use it the next time you sign in.', cls: 'approved' };
        }
        if (data.status === 'approved') {
            return { text: 'Your new password is active. Use it the next time you sign in.', cls: 'approved' };
        }
        if (data.status === 'rejected') {
            return {
                text: 'Your request was declined.' + (data.rejectReason ? '\n' + data.rejectReason : ''),
                cls: 'rejected'
            };
        }
        return { text: 'Request status: ' + data.status, cls: '' };
    }

    function refreshStatus() {
        if (!accessToken()) {
            setStatus('Sign in to request a password change.', '');
            return;
        }
        apiRequest('/api/password-change/mine').then(function (data) {
            var info = describeStatus(data);
            setStatus(info.text, info.cls);
        }).catch(function (error) {
            if (error.status === 401 || error.status === 403) {
                setStatus('Sign in to request a password change.', '');
            }
        });
    }

    function buildPanel() {
        var panel = document.createElement('div');
        panel.id = PANEL_ID;

        var title = document.createElement('p');
        title.className = 'acctreq-title';
        title.textContent = 'Password';
        panel.appendChild(title);

        var status = document.createElement('p');
        status.id = 'acctreqPwStatus';
        status.className = 'acctreq-status';
        status.textContent = 'Checking\u2026';
        panel.appendChild(status);

        var button = document.createElement('button');
        button.type = 'button';
        button.className = 'raised button-submit';
        button.id = 'acctreqPwButton';
        button.textContent = 'Request a password change';
        button.addEventListener('click', openOverlay);
        panel.appendChild(button);

        var hint = document.createElement('p');
        hint.className = 'acctreq-hint';
        hint.textContent = 'Choose the password you want. An administrator must approve it before it becomes active.';
        panel.appendChild(hint);

        return panel;
    }

    function openOverlay() {
        var overlay = ensureOverlay();
        var error = document.getElementById('acctreqPwError');
        if (error) {
            error.hidden = true;
            error.textContent = '';
        }
        overlay.hidden = false;
        var input = document.getElementById('acctreqPwNew');
        if (input) {
            input.focus();
        }
    }

    function closeOverlay() {
        var overlay = document.getElementById(OVERLAY_ID);
        if (overlay) {
            overlay.hidden = true;
        }
        busy = false;
        var send = document.getElementById('acctreqPwSend');
        if (send) {
            send.disabled = false;
            send.textContent = 'Send request';
        }
        ['acctreqPwNew', 'acctreqPwConfirm', 'acctreqPwNote'].forEach(function (id) {
            var field = document.getElementById(id);
            if (field) {
                field.value = '';
            }
        });
        var error = document.getElementById('acctreqPwError');
        if (error) {
            error.hidden = true;
            error.textContent = '';
        }
    }

    function showDialogError(text) {
        var error = document.getElementById('acctreqPwError');
        if (error) {
            error.textContent = text;
            error.hidden = false;
        }
    }

    function sendRequest() {
        if (busy) {
            return;
        }

        var newField = document.getElementById('acctreqPwNew');
        var confirmField = document.getElementById('acctreqPwConfirm');
        var noteField = document.getElementById('acctreqPwNote');
        var send = document.getElementById('acctreqPwSend');

        var password = newField ? newField.value : '';
        var confirmation = confirmField ? confirmField.value : '';

        if (password.length < minPasswordLength) {
            showDialogError('Use at least ' + minPasswordLength + ' characters.');
            return;
        }
        if (password.length > 128) {
            showDialogError('Use 128 characters or fewer.');
            return;
        }
        if (password !== confirmation) {
            showDialogError('The two passwords do not match.');
            return;
        }

        busy = true;
        if (send) {
            send.disabled = true;
            send.textContent = 'Sending\u2026';
        }

        apiRequest('/api/password-change', {
            method: 'POST',
            body: {
                newPassword: password,
                note: noteField ? noteField.value : ''
            }
        }).then(function () {
            closeOverlay();
            showToast('Request sent to the administrator.');
            refreshStatus();
        }).catch(function (error) {
            busy = false;
            if (send) {
                send.disabled = false;
                send.textContent = 'Send request';
            }
            showDialogError(error.message || 'Could not send the request.');
        });
    }

    function showToast(text, isError) {
        var existing = document.querySelector('.acctreq-toast');
        if (existing) {
            existing.remove();
        }
        var toast = document.createElement('div');
        toast.className = 'acctreq-toast';
        toast.textContent = text;
        toast.style.cssText = [
            'position:fixed', 'left:50%', 'bottom:26px', 'transform:translateX(-50%)',
            'z-index:100001', 'max-width:90vw', 'padding:11px 16px', 'border-radius:10px',
            'font-size:.92em', 'font-weight:600', 'color:#fff',
            'background:' + (isError ? '#8b1e16' : '#1f7a3a'),
            'box-shadow:0 10px 30px rgba(0,0,0,.35)'
        ].join(';');
        document.body.appendChild(toast);
        window.setTimeout(function () { toast.remove(); }, 3500);
    }

    function isOwnProfile() {
        var match = window.location.hash.match(/^#\/userprofile(?:\?(.*))?/);
        if (!match) {
            return false;
        }
        var query = match[1] || '';
        var params = new URLSearchParams(query);
        var target = params.get('userId');
        if (!target) {
            return true;
        }
        var me = currentUserId();
        return !me || String(target).toLowerCase() === me.toLowerCase();
    }

    function updateProfile() {
        var onProfile = /^#\/userprofile/.test(window.location.hash);
        if (!onProfile) {
            return;
        }

        var page = document.getElementById('userProfilePage');
        var existing = document.getElementById(PANEL_ID);
        if (!page) {
            if (existing) {
                existing.remove();
            }
            return;
        }

        if (!passwordHelp) {
            // Password help is disabled; leave Jellyfin's own form alone.
            return;
        }

        // Jellyfin's built-in password form would change the password without
        // review, so it is hidden and replaced by the request panel.
        var password = page.querySelector('.passwordSection');
        if (password) {
            password.classList.add('hide');
        }

        if (!isOwnProfile()) {
            if (existing) {
                existing.remove();
            }
            return;
        }

        if (existing && existing.isConnected) {
            return;
        }
        if (existing) {
            existing.remove();
        }

        var row = page.querySelector('.readOnlyContent');
        if (!row || !row.parentNode) {
            return;
        }

        var panel = buildPanel();
        row.parentNode.insertBefore(panel, row.nextSibling);
        refreshStatus();
    }

    // Replace Jellyfin's forgot-password flow with the administrator request form.
    function onForgotPasswordClick(event) {
        if (!passwordHelp) {
            return;
        }

        var node = event.target;
        if (!node || node.nodeType !== 1 || typeof node.closest !== 'function') {
            return;
        }

        var forgot = node.closest('.btnForgotPassword');
        if (!forgot) {
            return;
        }

        event.preventDefault();
        event.stopImmediatePropagation();

        var username = '';
        var input = document.getElementById('txtManualName');
        if (input && input.value) {
            username = input.value.trim();
        }

        var url = forgotUrl;
        if (username) {
            url += '?username=' + encodeURIComponent(username);
        }

        window.location.href = url;
    }

    function update() {
        updateLogin();
        updateProfile();
    }

    var timer = null;
    function schedule() {
        if (timer !== null) {
            return;
        }

        timer = window.setTimeout(function () {
            timer = null;
            update();
        }, 50);
    }

    baseUrl = computeBaseUrl();
    registerUrl = baseUrl + '/AccountRequests/Register';
    forgotUrl = baseUrl + '/AccountRequests/Forgot';
    apiPrefix = baseUrl + '/AccountRequests';

    document.addEventListener('click', onForgotPasswordClick, true);
    window.addEventListener('hashchange', schedule);

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', schedule, { once: true });
    } else {
        schedule();
    }

    new MutationObserver(schedule).observe(document.documentElement, {
        childList: true,
        subtree: true
    });
})();
