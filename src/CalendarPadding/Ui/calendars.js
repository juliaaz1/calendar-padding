// The Calendars section: the work calendar, other calendars, their sign-ins and the connection settings.
(function (root) {
    'use strict';

    const L = root.PadLogic;
    const D = root.PadDom;
    const h = D.h;

    function render(ctx) {
        const s = ctx.state;
        const calendars = s.doc.extraCalendars || [];
        return h('div', null, [
            h('h1', { text: 'Calendars' }),
            h('p', { class: 'lead spaced', text: 'Padding goes on your work calendar. Events from your other calendars get padded too, and show there as Busy.' }),
            s.signInsError ? h('p', { class: 'notice', text: 'Saved sign-ins can’t be read, so you can’t sign in here yet. ' + s.signInsError }) : null,
            D.errorSlot('extraCalendars'),
            h('div', { class: 'list' }, [workRow(ctx)].concat(calendars.map(function (_, i) { return calendarRow(ctx, i); }))),
            D.button({
                text: 'Add a calendar', kind: 'outline spaced-top', key: 'calendar-add',
                onclick: function () {
                    const index = calendars.length;
                    s.openCalendar = index;
                    ctx.edit(function (d) { d.extraCalendars = (d.extraCalendars || []).concat([L.newCalendar(d.extraCalendars)]); },
                        { render: true, focus: 'calendar-' + index + '-key' });
                }
            }),
            connection(ctx)
        ]);
    }

    function signInEntry(s, key) {
        const wanted = String(key || '').toLowerCase();
        return (s.calendars || []).find(function (c) { return c.key.toLowerCase() === wanted; }) || null;
    }

    function statusOf(s, key, entry) {
        if (s.rowNotes[key]) {
            return { text: s.rowNotes[key], ok: false };
        }
        const view = L.signInView(entry);
        if (!view) {
            return { text: s.calendars ? 'Save, then sign in' : '', ok: false };
        }
        return { text: view.text, ok: view.ok, bad: view.button === 'signInAgain' };
    }

    function statusClass(status) {
        return status.ok ? 'row-status ok' : status.bad ? 'row-status bad' : 'row-status';
    }

    function signButton(ctx, key, name, entry) {
        const s = ctx.state;
        if (!entry || entry.state === 'notNeeded') {
            return null;
        }
        if (s.signingIn === key) {
            return D.button({ text: 'Cancel sign-in', key: 'sign-' + key, ariaLabel: 'Cancel sign-in to ' + name, onclick: function () { ctx.actions.cancelSignIn(); } });
        }
        const button = L.signInView(entry).button;
        const signOut = button === 'signOut';
        const text = signOut ? 'Sign out' : button === 'signInAgain' ? 'Sign in again' : 'Sign in';
        return D.button({
            text: text,
            kind: signOut ? 'secondary wide' : 'primary wide',
            key: 'sign-' + key,
            ariaLabel: (signOut ? 'Sign out of ' : text + ' to ') + name,
            disabled: s.signingIn != null,
            onclick: function () { (signOut ? ctx.actions.signOut : ctx.actions.signIn)(key); }
        });
    }

    function workRow(ctx) {
        const s = ctx.state;
        const entry = signInEntry(s, L.WORK_KEY);
        const status = statusOf(s, L.WORK_KEY, entry);
        return h('div', { class: 'list-item' }, [
            h('div', { class: 'row' }, [
                h('div', { class: 'row-text wide' }, [
                    h('div', { class: 'row-title', text: 'Work calendar' }),
                    h('div', { class: 'row-sub', text: 'Outlook or Microsoft 365. Padding is written here.' })
                ]),
                h('span', { class: statusClass(status), text: status.text }),
                h('div', { class: 'row-actions' }, signButton(ctx, L.WORK_KEY, 'your work calendar', entry))
            ])
        ]);
    }

    function calendarRow(ctx, i) {
        const s = ctx.state;
        const calendar = s.doc.extraCalendars[i];
        const type = L.calendarType(calendar.type);
        const signs = !!(type && type.signIn);
        const entry = signs ? signInEntry(s, calendar.key) : null;
        const status = signs ? statusOf(s, calendar.key, entry) : { text: s.rowNotes[calendar.key] || 'Read at every check', ok: !s.rowNotes[calendar.key] };
        const open = s.openCalendar === i;
        const name = calendar.key || 'New calendar';
        const path = 'extraCalendars[' + i + ']';
        const title = h('div', { class: 'row-title' });
        const kind = h('div', { class: 'row-sub' });
        ctx.live(function () {
            const c = s.doc.extraCalendars[i];
            title.textContent = c.key || 'New calendar';
            kind.textContent = L.calendarKindText(c.type);
        });
        return h('div', { class: 'list-item' }, [
            h('div', { class: 'row' }, [
                h('div', { class: 'row-text wide' }, [
                    title,
                    kind,
                    h('div', { class: 'row-problem', 'data-error-prefix': path, hidden: true, text: 'Needs a fix. Open it to see what.' })
                ]),
                h('span', { class: statusClass(status), text: status.text }),
                h('div', { class: 'row-actions' }, [
                    signButton(ctx, calendar.key, name, entry),
                    D.button({
                        text: open ? 'Close' : 'Edit',
                        key: 'calendar-' + i + '-toggle',
                        expanded: open,
                        ariaLabel: (open ? 'Close ' : 'Edit ') + name,
                        onclick: function () {
                            s.openCalendar = open ? null : i;
                            ctx.render('calendar-' + i + '-toggle');
                        }
                    })
                ])
            ]),
            open ? calendarEditor(ctx, i, path) : null
        ]);
    }

    function calendarEditor(ctx, i, path) {
        const s = ctx.state;
        const calendar = s.doc.extraCalendars[i];
        const type = L.calendarType(calendar.type);
        const typeValue = type ? type.value : '';
        const options = (type ? [] : [{ value: '', label: 'Pick a type' }]).concat(L.CALENDAR_TYPES);
        const text = function (label, key, prop, o) {
            return D.field(Object.assign({
                label: label,
                key: 'calendar-' + i + '-' + key,
                value: calendar[prop],
                width: 'wide',
                oninput: function (e) {
                    const value = e.target.value;
                    ctx.edit(function (d) { d.extraCalendars[i][prop] = value; });
                }
            }, o || {}));
        };
        const signs = type && type.signIn;
        const isCalDav = typeValue === 'CalDav';
        return h('div', { class: 'editor' }, [
            D.errorSlot(path),
            h('div', { class: 'field-row' }, [
                text('Name', 'key', 'key', {
                    width: 'name',
                    hint: 'Letters, digits, - and _. A new name needs a new sign-in.'
                }),
                D.selectField({
                    label: 'Type',
                    key: 'calendar-' + i + '-type',
                    value: typeValue,
                    width: 'match',
                    options: options,
                    onchange: function (e) {
                        const value = e.target.value;
                        ctx.edit(function (d) { d.extraCalendars[i] = L.withCalendarType(d.extraCalendars[i], value); }, { render: true });
                    }
                })
            ]),
            signs ? text('Calendar ID', 'id', 'calendarId', {
                hint: typeValue === 'Google'
                    ? 'Optional. Leave blank or enter primary for the account’s main calendar.'
                    : 'Optional. Leave blank for the account’s main calendar.'
            }) : null,
            !signs && type ? text('Environment variable with the address', 'url', 'urlEnv', {
                path: path + '.urlEnv',
                placeholder: isCalDav ? 'PAD_FAMILY_CALDAV_URL' : 'PAD_HOLIDAYS_ICS_URL',
                hint: 'The name of the variable that holds the calendar’s address. The address itself stays out of the settings file.'
            }) : null,
            isCalDav ? h('div', { class: 'field-row' }, [
                text('Environment variable with the user name', 'user', 'usernameEnv', { path: path + '.usernameEnv', placeholder: 'PAD_FAMILY_CALDAV_USER' }),
                text('Environment variable with the password', 'password', 'passwordEnv', { path: path + '.passwordEnv', placeholder: 'PAD_FAMILY_CALDAV_PASSWORD' })
            ]) : null,
            !signs && type ? text('Your email address in this calendar', 'email', 'email', {
                type: 'email',
                hint: 'Optional. Invitations you declined at this address count as free.'
            }) : null,
            h('div', { class: 'editor-actions' }, [
                h('span', { class: 'spacer' }),
                D.button({
                    text: 'Remove calendar', kind: 'danger-link', key: 'calendar-' + i + '-remove',
                    onclick: function () {
                        s.openCalendar = null;
                        ctx.edit(function (d) { d.extraCalendars = L.removeItem(d.extraCalendars, i); },
                            { render: true, clearErrors: 'extraCalendars', focus: 'calendar-add' });
                    }
                }),
                D.button({
                    text: 'Done', kind: 'primary', key: 'calendar-' + i + '-done',
                    onclick: function () {
                        s.openCalendar = null;
                        ctx.render('calendar-' + i + '-toggle');
                    }
                })
            ])
        ]);
    }

    function connection(ctx) {
        const s = ctx.state;
        const value = function (prop) { return (s.doc.connection || {})[prop]; };
        const note = function (field) { return L.environmentNote((s.connectionEnvironment || []).find(function (e) { return e.field === field; })); };
        // App IDs and the tenant are kept without spaces around them.
        const set = function (prop) {
            return function (e) {
                const text = e.target.value.trim();
                ctx.edit(function (d) {
                    d.connection = d.connection || {};
                    d.connection[prop] = text;
                });
            };
        };
        return h('section', { class: 'subsection', 'aria-labelledby': 'connection-title' }, [
            h('h2', { id: 'connection-title', text: 'Connection' }),
            h('p', { class: 'card-text', text: 'The app IDs used to sign in. They are public identifiers. When PAD_MS_CLIENT_ID, PAD_MS_TENANT or PAD_GOOGLE_CLIENT_ID is set on this computer, it is used instead. The Microsoft app ID is needed. The Google app ID and client secret are needed only for Google calendars.' }),
            h('div', { class: 'form-column' }, [
                D.field({ label: 'Microsoft app ID', key: 'conn-ms-id', path: 'connection.microsoftClientId', value: value('microsoftClientId'), note: note('microsoftClientId'), width: 'full', placeholder: '00000000-0000-0000-0000-000000000000', oninput: set('microsoftClientId') }),
                D.field({
                    label: 'Microsoft tenant', key: 'conn-ms-tenant', path: 'connection.microsoftTenant', value: value('microsoftTenant'), note: note('microsoftTenant'), width: 'full', placeholder: 'organizations',
                    hint: 'Leave blank for any work or school account. Enter consumers for an Outlook.com work calendar, or your tenant ID.',
                    oninput: set('microsoftTenant')
                }),
                D.field({ label: 'Google app ID', key: 'conn-google-id', path: 'connection.googleClientId', value: value('googleClientId'), note: note('googleClientId'), width: 'full', placeholder: '000000000000-example.apps.googleusercontent.com', oninput: set('googleClientId') }),
                googleSecret(ctx)
            ])
        ]);
    }

    // The Google client secret is saved with the sign-ins on its own and is never shown.
    // What was typed in the secret box and not saved yet. It lives only in this page while the window is open.
    let secretDraft = '';

    function googleSecret(ctx) {
        const s = ctx.state;
        const hint = 'Kept with your saved sign-ins on this computer. It is never written to the settings file.';
        const secretNote = L.environmentNote((s.connectionEnvironment || []).find(function (e) { return e.field === 'googleClientSecret'; }));
        if (s.googleSecretSaved && !s.replacingSecret) {
            secretDraft = '';
            const labelId = D.newId('g');
            return h('div', { class: 'field' }, [
                h('span', { class: 'field-label', id: labelId, text: 'Google client secret' }),
                h('div', { class: 'secret-line' }, [
                    h('span', { class: 'saved-pill', text: 'Saved' }),
                    D.button({ text: 'Replace', key: 'secret-replace', describedBy: labelId, onclick: function () { s.replacingSecret = true; ctx.render('secret-input'); } }),
                    D.button({ text: 'Remove', kind: 'danger-link', key: 'secret-remove', describedBy: labelId, onclick: function () { ctx.actions.clearGoogleSecret(); } })
                ]),
                h('span', { class: 'hint', text: hint }),
                D.environmentNote(secretNote),
                D.errorSlot('connection.googleClientSecret')
            ]);
        }
        const wrapper = D.field({
            label: 'Google client secret', key: 'secret-input', path: 'connection.googleClientSecret', type: 'password', width: 'full', autocomplete: 'new-password',
            hint: hint, value: secretDraft, note: secretNote,
            oninput: function (e) { secretDraft = e.target.value; }
        });
        const input = wrapper.querySelector('input');
        input.addEventListener('keydown', function (e) {
            if (e.key === 'Enter') {
                ctx.actions.setGoogleSecret(input.value);
            }
        });
        D.append(wrapper, h('div', { class: 'secret-line' }, [
            D.button({ text: 'Save secret', kind: 'outline', key: 'secret-save', onclick: function () { ctx.actions.setGoogleSecret(input.value); } }),
            s.replacingSecret ? D.button({ text: 'Cancel', key: 'secret-cancel', onclick: function () { s.replacingSecret = false; secretDraft = ''; ctx.render('secret-replace'); } }) : null
        ]));
        return wrapper;
    }

    root.PadViews = root.PadViews || {};
    root.PadViews.calendars = render;
})(window);
