// Loads the settings, draws the sections, and saves, checks and signs in through the program.
(function (root) {
    'use strict';

    const L = root.PadLogic;
    const D = root.PadDom;
    const B = root.PadBridge;
    const h = D.h;
    const doc = root.document;

    const VALIDATE_DELAY_MS = 400;
    const STATUS_EVERY_MS = 30000;
    const SAVED_TEXT = 'All changes saved. The service uses them at its next check.';
    const UNSAVED_TEXT = 'You have changes that aren’t saved yet.';
    const NEW_FILE_TEXT = 'These settings aren’t saved yet. Save changes to create the settings file.';
    const FIX_TEXT = 'Some settings need a fix. They’re marked in red.';
    const SAVED_NEEDS_FIX_TEXT = 'Saved. Calendar padding can’t use these settings until the ones marked in red are fixed.';
    const FIRST_RUN_TEXT = 'Add the Microsoft app ID under Calendars, Connection, then save.';
    const WHOLE_NUMBER = 'Enter a whole number.';
    const BACKUP_EXTENSION = '.bak';

    const state = {
        section: 'rules',
        doc: null,
        loadErrors: null,
        savedText: null,
        lastWrite: '0',
        exists: true,
        hasOwnComments: false,
        commentsAccepted: false,
        paths: null,
        googleSecretSaved: false,
        microsoftAppId: null,
        connectionEnvironment: [],
        replacingSecret: false,
        errors: [],
        localErrors: {},
        notice: null,
        saving: false,
        removing: false,
        openRule: null,
        openKeepFree: null,
        openCalendar: null,
        advancedOpen: false,
        stashedLimit: null,
        zones: null,
        zonesError: null,
        zoneQuery: '',
        status: null,
        background: null,
        backgroundError: null,
        backgroundBusy: false,
        calendars: null,
        signInsError: null,
        signingIn: null,
        rowNotes: {}
    };

    let liveUpdaters = [];
    let validateTimer = null;
    let validateSeq = 0;
    let reportedDirty = false;
    let pendingRender = false;
    let dirtyReports = Promise.resolve();

    const ctx = {
        state: state,
        live: function (fn) {
            liveUpdaters.push(fn);
            fn();
        },
        render: function (focus) { render(focus); },
        edit: edit,
        number: number,
        hasLocalError: function (path) { return Object.prototype.hasOwnProperty.call(state.localErrors, path); },
        clearLocalError: function (path) {
            delete state.localErrors[path];
            applyErrors();
            updateSaveBar();
        },
        setNotice: setNotice,
        actions: {}
    };

    // Changes the settings. options: { render, focus, clearErrors }.
    function edit(mutate, options) {
        const o = options || {};
        mutate(state.doc);
        state.notice = null;
        if (o.clearErrors) {
            state.errors = state.errors.filter(function (e) { return !L.errorIsUnder(e.path, o.clearErrors); });
            Object.keys(state.localErrors).forEach(function (p) {
                if (L.errorIsUnder(p, o.clearErrors)) {
                    delete state.localErrors[p];
                }
            });
        }
        if (o.render) {
            render(o.focus);
        } else {
            refreshLive();
            applyErrors();
        }
        scheduleValidate();
        updateSaveBar();
    }

    // Reads a whole number typed in a box at path and sets it, or marks the box when it isn't one.
    function number(path, text, setter) {
        const value = L.parseWholeNumber(text);
        if (typeof value === 'number' && isNaN(value)) {
            state.localErrors[path] = WHOLE_NUMBER;
            state.notice = null;
            applyErrors();
            updateSaveBar();
            return;
        }
        delete state.localErrors[path];
        edit(function (d) { setter(d, value); });
    }

    function setNotice(text) {
        state.notice = text;
        updateSaveBar();
    }

    // True when the settings differ from the file as opened or last saved.
    function hasEdits() {
        return !!state.doc && (L.canonical(L.buildDocument(state.doc)) !== state.savedText
            || Object.keys(state.localErrors).length > 0);
    }

    // True when Save would write something: there are edits, or there is no settings file yet.
    function isDirty() {
        return !state.exists || hasEdits();
    }

    // Tells the program whether closing the window should ask first. Reports are sent one after another, in order.
    function reportDirty(always) {
        const dirty = hasEdits();
        if (always || dirty !== reportedDirty) {
            reportedDirty = dirty;
            dirtyReports = dirtyReports.then(function () { return B.request('dirty', { dirty: dirty }); });
        }
    }

    function allErrors() {
        return state.errors.concat(Object.keys(state.localErrors).map(function (p) { return { path: p, message: state.localErrors[p] }; }));
    }

    // Drawing.

    function render(focus) {
        pendingRender = false;
        D.keepFocus(function () {
            liveUpdaters = [];
            renderNav();
            renderMain();
            applyErrors();
            updateSaveBar();
            renderStatus();
        }, focus);
    }

    function typingInContent() {
        const active = doc.activeElement;
        return !!active && doc.getElementById('content').contains(active)
            && (active.tagName === 'INPUT' || active.tagName === 'SELECT');
    }

    // Redraws for news from the program. Waits while a box in the content has focus, and redraws once focus leaves it.
    function backgroundRender() {
        if (typingInContent()) {
            pendingRender = true;
            return;
        }
        render();
    }

    function refreshLive() {
        liveUpdaters.forEach(function (fn) { fn(); });
    }

    function renderNav() {
        const nav = doc.getElementById('nav-sections');
        nav.textContent = '';
        const disabled = !state.doc;
        L.SECTIONS.forEach(function (section) {
            const current = state.section === section.id;
            nav.appendChild(h('button', {
                type: 'button',
                class: current ? 'nav-item current' : 'nav-item',
                key: 'nav-' + section.id,
                'aria-current': current ? 'page' : null,
                disabled: disabled,
                onclick: function () { pickSection(section.id); }
            }, [
                h('span', { text: section.label }),
                h('span', { class: 'nav-problem', 'data-section-problem': section.id, hidden: true }, [
                    h('span', { 'aria-hidden': 'true', class: 'nav-dot' }),
                    h('span', { class: 'visually-hidden', text: ' (needs a fix)' })
                ])
            ]));
        });
        renderAccount();
    }

    function renderAccount() {
        const status = doc.getElementById('account-status');
        const action = doc.getElementById('account-action');
        if (state.signInsError) {
            status.className = 'account-status bad';
            status.textContent = 'Saved sign-ins can’t be read. See Calendars.';
            action.textContent = '';
            return;
        }
        const work = (state.calendars || []).find(function (c) { return c.key === L.WORK_KEY; });
        const view = L.signInView(work);
        status.className = 'account-status' + (view && view.ok ? ' ok' : view && view.button === 'signInAgain' ? ' bad' : '');
        status.textContent = !view ? '' : view.ok ? 'Signed in to Outlook' : view.text;
        action.textContent = '';
        if (!view || view.ok) {
            return;
        }
        const text = state.signingIn === L.WORK_KEY ? 'Cancel sign-in' : view.button === 'signInAgain' ? 'Sign in again' : 'Sign in';
        D.append(action, D.button({
            text: text,
            kind: state.signingIn === L.WORK_KEY ? 'account-button' : 'primary account-button',
            key: 'account-sign',
            ariaLabel: text === 'Cancel sign-in' ? 'Cancel sign-in to your work calendar' : text + ' to your work calendar',
            disabled: state.signingIn != null && state.signingIn !== L.WORK_KEY,
            onclick: function () {
                if (state.signingIn === L.WORK_KEY) {
                    ctx.actions.cancelSignIn();
                } else {
                    ctx.actions.signIn(L.WORK_KEY);
                }
            }
        }));
    }

    // Shown while the work calendar isn't signed in, or while a saved sign-in couldn't be used at the last check.
    function signInNotice() {
        if (state.microsoftAppId === 'missing') {
            return null;
        }
        const notice = L.signInNotice(state.calendars);
        if (!notice) {
            return null;
        }
        const signing = state.signingIn === notice.key;
        return h('div', { class: 'notice' }, [
            h('p', { class: 'notice-text', text: signing ? 'Finish signing in with your browser.' : notice.text }),
            D.button({
                text: signing ? 'Cancel sign-in' : notice.button,
                kind: signing ? 'outline notice-action' : 'primary notice-action',
                key: 'notice-sign',
                disabled: state.signingIn != null && !signing,
                onclick: function () {
                    if (signing) {
                        ctx.actions.cancelSignIn();
                    } else {
                        ctx.actions.signIn(notice.key);
                    }
                }
            })
        ]);
    }

    function pickSection(id) {
        state.section = id;
        render('nav-' + id);
        doc.getElementById('content').scrollTop = 0;
    }

    function renderMain() {
        const content = doc.getElementById('content-inner');
        content.textContent = '';
        doc.getElementById('save-bar').hidden = !state.doc;
        if (!state.doc) {
            content.appendChild(state.loadErrors ? loadFailure() : h('p', { class: 'lead', text: 'Opening your settings…' }));
            return;
        }
        D.append(content, [
            firstRunNotice(),
            signInNotice(),
            banner(),
            h('div', { class: 'unplaced', id: 'unplaced-errors', hidden: true }),
            root.PadViews[state.section](ctx)
        ]);
    }

    function settingsPath() {
        return (state.paths && state.paths.settingsFile) || 'settings.yaml';
    }

    // Where the settings file is copied before it is replaced.
    function backupPath() {
        return settingsPath() + BACKUP_EXTENSION;
    }

    function banner() {
        if (state.exists) {
            return null;
        }
        return h('p', { class: 'notice' }, 'There’s no settings file yet, so these are the starting values. Save changes to create '
            + settingsPath() + '.');
    }

    // Shown until a Microsoft app ID is saved or set on this computer.
    function firstRunNotice() {
        if (state.microsoftAppId !== 'missing') {
            return null;
        }
        return h('div', { class: 'notice' }, [
            h('p', { class: 'notice-text', text: FIRST_RUN_TEXT }),
            D.button({ text: 'Go to Connection', kind: 'outline notice-action', key: 'first-run-go', onclick: goToConnection })
        ]);
    }

    function goToConnection() {
        state.section = 'calendars';
        render('conn-ms-id');
        const target = doc.querySelector('[data-key="conn-ms-id"]');
        if (target) {
            target.scrollIntoView({ block: 'center' });
        }
    }

    // Shown when the settings file can't be read. The loader's messages name the setting and line.
    function loadFailure() {
        return h('div', null, [
            h('h1', { class: 'spaced', text: 'Your settings file has problems' }),
            h('p', { class: 'lead', text: 'Calendar padding couldn’t read ' + settingsPath() + ':' }),
            h('ul', { class: 'problem-list' }, state.loadErrors.map(function (e) { return h('li', { text: e.message }); })),
            h('p', { class: 'lead', text: 'Fix the file in a text editor and choose Try again, or start from the defaults. Starting from the defaults keeps your current file as ' + backupPath() + '.' }),
            h('div', { class: 'button-line' }, [
                D.button({ text: 'Start from the defaults', kind: 'primary', key: 'start-defaults', onclick: startFromDefaults }),
                D.button({ text: 'Try again', key: 'try-again', onclick: reload })
            ])
        ]);
    }

    // Shows each error next to its field, marks rows and sections that hold errors, and lists the rest at the top.
    function applyErrors() {
        if (!state.doc) {
            return;
        }
        const errors = allErrors();
        const placed = new Set();
        doc.querySelectorAll('[data-error-for]').forEach(function (slot) {
            const paths = slot.getAttribute('data-error-for').split(' ').filter(Boolean);
            const mine = errors.filter(function (e) { return paths.indexOf(e.path) >= 0; });
            mine.forEach(function (e) { placed.add(e); });
            const text = mine.map(function (e) { return L.friendlyError(e.message); }).join(' ');
            if (slot.textContent !== text) {
                slot.textContent = text;
            }
            slot.hidden = mine.length === 0;
        });
        doc.querySelectorAll('[data-path]').forEach(function (input) {
            const path = input.getAttribute('data-path');
            const bad = errors.some(function (e) { return e.path === path; });
            input.setAttribute('aria-invalid', bad ? 'true' : 'false');
        });
        doc.querySelectorAll('[data-error-prefix]').forEach(function (badge) {
            const prefix = badge.getAttribute('data-error-prefix');
            const mine = errors.filter(function (e) { return L.errorIsUnder(e.path, prefix); });
            mine.forEach(function (e) { placed.add(e); });
            badge.hidden = mine.length === 0;
        });
        doc.querySelectorAll('[data-section-problem]').forEach(function (marker) {
            const section = marker.getAttribute('data-section-problem');
            marker.hidden = !errors.some(function (e) { return L.sectionOf(e.path) === section; });
        });
        const unplaced = doc.getElementById('unplaced-errors');
        if (unplaced) {
            const rest = errors.filter(function (e) {
                return !placed.has(e) && (e.path === '' || L.sectionOf(e.path) === state.section);
            });
            unplaced.textContent = '';
            rest.forEach(function (e) { unplaced.appendChild(h('p', { text: L.friendlyError(e.message) })); });
            unplaced.hidden = rest.length === 0;
        }
    }

    // The latest notice, or that some settings need a fix, followed by whether there are changes that aren't saved.
    function saveBarText() {
        const parts = [];
        if (state.notice) {
            parts.push(state.notice);
        } else if (allErrors().length > 0) {
            parts.push(FIX_TEXT);
        }
        const unsaved = state.saving ? null : !state.exists ? NEW_FILE_TEXT : hasEdits() ? UNSAVED_TEXT : null;
        if (unsaved && parts.indexOf(unsaved) < 0) {
            parts.push(unsaved);
        }
        return parts.length > 0 ? parts.join(' ') : SAVED_TEXT;
    }

    function updateSaveBar() {
        const text = doc.getElementById('save-text');
        const button = doc.getElementById('save');
        const message = saveBarText();
        if (text.textContent !== message) {
            text.textContent = message;
        }
        button.disabled = state.saving || !state.doc;
        reportDirty(false);
    }

    function renderStatus() {
        const line = L.statusLine(state.status, Date.now());
        doc.getElementById('service-dot').className = 'dot ' + line.tone;
        const text = doc.getElementById('service-text');
        if (text.textContent !== line.text) {
            text.textContent = line.text;
        }
    }

    // Checking and saving.

    function scheduleValidate() {
        clearTimeout(validateTimer);
        validateTimer = setTimeout(validate, VALIDATE_DELAY_MS);
    }

    async function validate() {
        if (!state.doc) {
            return;
        }
        const seq = ++validateSeq;
        const reply = await B.request('validate', { document: L.buildDocument(state.doc) });
        if (seq !== validateSeq) {
            return;
        }
        if (!reply.ok) {
            setNotice(reply.error);
            return;
        }
        state.errors = reply.errors || [];
        applyErrors();
        updateSaveBar();
    }

    // Resolves with true when the settings were saved.
    async function save() {
        if (state.saving || !state.doc) {
            return false;
        }
        clearTimeout(validateTimer);
        validateSeq++;
        if (Object.keys(state.localErrors).length > 0) {
            setNotice(FIX_TEXT);
            showFirstError();
            return false;
        }
        if (state.hasOwnComments && !state.commentsAccepted) {
            const go = await D.ask({
                title: 'Saving drops the notes in your settings file',
                text: 'Your settings file has notes written in it by hand. This window saves only the settings, so those notes go away. You’ll see this once.',
                confirm: 'Save anyway'
            });
            if (!go) {
                return false;
            }
            state.commentsAccepted = true;
        }
        state.saving = true;
        setNotice('Saving…');
        const built = L.buildDocument(state.doc);
        const reply = await B.request('save', { document: built, expectedLastWrite: state.lastWrite });
        state.saving = false;
        state.notice = null;
        if (!reply.ok) {
            setNotice(reply.error);
            return false;
        }
        if (reply.changedOnDisk) {
            return changedOnDisk(reply.lastWrite);
        }
        if (reply.saved) {
            state.lastWrite = reply.lastWrite;
            state.savedText = L.canonical(built);
            state.exists = true;
            state.hasOwnComments = false;
            state.errors = [];
            state.microsoftAppId = reply.microsoftAppId || state.microsoftAppId;
            render();
            await validate();
            if (!isDirty()) {
                setNotice(allErrors().length > 0 ? SAVED_NEEDS_FIX_TEXT : SAVED_TEXT);
            }
            refreshSignedIn();
            refreshStatus();
            return true;
        }
        const errors = reply.errors || [];
        if (errors.length === 1 && errors[0].path === '') {
            setNotice(errors[0].message);
            return false;
        }
        state.errors = errors;
        render();
        setNotice(FIX_TEXT);
        showFirstError();
        return false;
    }

    // Asks what to do when the file changed on disk since it was opened. lastWrite is the file's last write now. Resolves
    // with true when the settings were saved over it.
    async function changedOnDisk(lastWrite) {
        updateSaveBar();
        const choice = await D.choose({
            title: 'The settings file changed',
            text: 'Something else changed the settings file after this window opened it. Reload to see those changes and lose the changes made here, '
                + 'or overwrite the file with the settings in this window.',
            buttons: [
                { text: 'Keep editing', value: 'keep' },
                { text: 'Overwrite', value: 'overwrite' },
                { text: 'Reload', value: 'reload', kind: 'primary' }
            ],
            focus: 'reload',
            cancelValue: 'keep'
        });
        if (choice === 'overwrite') {
            state.lastWrite = lastWrite;
            return save();
        }
        if (choice === 'reload') {
            await reload();
        } else {
            setNotice('Not saved. The settings file changed on disk. Save again to reload it or overwrite it.');
        }
        return false;
    }

    // Opens the section, row or details that hold the first error and moves focus there.
    function showFirstError() {
        const first = allErrors()[0];
        if (!first || first.path === '') {
            return;
        }
        const section = L.sectionOf(first.path);
        if (section) {
            state.section = section;
        }
        const index = /\[(\d+)\]/.exec(first.path);
        if (index && first.path.indexOf('rules') === 0) {
            state.openRule = Number(index[1]);
        } else if (first.path.indexOf('defaultPadding') === 0) {
            state.openRule = 'default';
        } else if (index && first.path.indexOf('keepFree') === 0) {
            state.openKeepFree = Number(index[1]);
        } else if (index && first.path.indexOf('extraCalendars') === 0) {
            state.openCalendar = Number(index[1]);
        }
        render();
        const target = doc.querySelector('[data-path="' + first.path + '"]')
            || doc.querySelector('.field-error:not([hidden])')
            || doc.querySelector('.unplaced:not([hidden])');
        if (!target) {
            return;
        }
        if (target.matches('input, select, button')) {
            target.focus();
        } else {
            target.scrollIntoView({ block: 'center' });
        }
    }

    // Loading.

    function applyOpen(reply) {
        state.paths = reply.paths || state.paths;
        state.googleSecretSaved = !!reply.googleSecretSaved;
        state.microsoftAppId = reply.microsoftAppId || null;
        state.connectionEnvironment = reply.connectionEnvironment || [];
        state.lastWrite = reply.lastWrite || '0';
        state.exists = reply.exists !== false;
        state.hasOwnComments = !!reply.hasOwnComments;
        state.errors = reply.document ? reply.errors || [] : [];
        state.localErrors = {};
        state.openRule = null;
        state.openKeepFree = null;
        state.openCalendar = null;
        state.stashedLimit = null;
        if (reply.document) {
            state.doc = reply.document;
            state.loadErrors = null;
            state.savedText = L.canonical(L.buildDocument(reply.document));
        } else {
            state.doc = null;
            state.loadErrors = reply.errors || [];
        }
    }

    async function reload() {
        const reply = await B.request('open');
        if (!reply.ok) {
            state.doc = null;
            state.loadErrors = [{ path: '', message: reply.error }];
        } else {
            applyOpen(reply);
        }
        state.notice = null;
        render();
        if (state.doc) {
            scheduleValidate();
        }
    }

    async function startFromDefaults() {
        const go = await D.ask({
            title: 'Start from the defaults?',
            text: 'Your padding rules, busy days and calendars go back to the defaults. The app IDs under Connection are kept when they can still be read. '
                + 'If calendar padding is running, it is stopped first. '
                + 'Your current settings file is kept as ' + backupPath() + ', replacing any older copy with that name.',
            confirm: 'Start from the defaults'
        });
        if (!go) {
            return;
        }
        const reply = await B.request('startFromDefaults');
        refreshStatus();
        if (!reply.ok) {
            state.loadErrors = [{ path: '', message: reply.error }];
            render();
            return;
        }
        if (!reply.saved) {
            state.loadErrors = reply.errors || [];
            render();
            return;
        }
        applyOpen(reply);
        state.section = 'rules';
        render('nav-rules');
        setNotice('Started from the defaults. Your old file is kept as ' + backupPath() + '.'
            + (reply.stopped ? ' Calendar padding was stopped. Press Start when your settings are ready.' : ''));
        refreshSignedIn();
        refreshBackground();
    }

    // Reads the sign-ins again when the last check time or signedInSinceCheck changed.
    async function refreshStatus() {
        const reply = await B.request('status');
        const before = state.status;
        state.status = reply.ok ? reply : { folderError: reply.error };
        renderStatus();
        if (before && reply.ok && (before.lastCheckUtc !== reply.lastCheckUtc || !!before.signedInSinceCheck !== !!reply.signedInSinceCheck)) {
            refreshSignedIn();
        }
    }

    // Redraws General only when what it shows changed.
    async function refreshBackground() {
        const reply = await B.request('background');
        const before = JSON.stringify([state.background, state.backgroundError]);
        state.background = reply.ok ? reply : null;
        state.backgroundError = reply.ok ? null : reply.error;
        if (state.section === 'general' && state.doc && before !== JSON.stringify([state.background, state.backgroundError])) {
            backgroundRender();
        }
    }

    async function refreshSignedIn() {
        const reply = await B.request('signedIn');
        state.calendars = reply.ok ? reply.calendars : null;
        state.signInsError = reply.ok ? null : reply.error;
        renderAccount();
        if (state.section === 'calendars' && state.doc) {
            backgroundRender();
        }
    }

    async function loadZones() {
        const reply = await B.request('zones');
        state.zones = reply.ok ? reply.zones : [];
        state.zonesError = reply.ok ? null : reply.error;
        if (state.section === 'general' && state.doc) {
            backgroundRender();
        }
    }

    // Actions from the sections.

    ctx.actions.signIn = async function (key) {
        state.signingIn = key;
        state.rowNotes[key] = 'Finish signing in with your browser';
        render('sign-' + key);
        setNotice('Signing in. Finish in the browser window that opened.');
        const reply = await B.request('signIn', { key: key });
        state.signingIn = null;
        delete state.rowNotes[key];
        if (reply.ok) {
            setNotice('Signed in.');
        } else if (reply.cancelled) {
            state.rowNotes[key] = 'Sign-in cancelled';
            setNotice('Sign-in cancelled.');
        } else {
            setNotice(reply.error);
        }
        await Promise.all([refreshSignedIn(), refreshStatus()]);
        render('sign-' + key);
    };

    ctx.actions.cancelSignIn = function () {
        B.request('cancelSignIn');
    };

    ctx.actions.signOut = async function (key) {
        delete state.rowNotes[key];
        const reply = await B.request('signOut', { key: key });
        setNotice(reply.ok ? 'Signed out.' : reply.error);
        await refreshSignedIn();
        render('sign-' + key);
    };

    ctx.actions.setGoogleSecret = async function (secret) {
        const reply = await B.request('setGoogleSecret', { secret: secret });
        if (!reply.ok) {
            setNotice(reply.error);
            return;
        }
        state.googleSecretSaved = true;
        state.replacingSecret = false;
        render('secret-replace');
        setNotice('Google client secret saved.');
        scheduleValidate();
        refreshStatus();
    };

    ctx.actions.clearGoogleSecret = async function () {
        const reply = await B.request('clearGoogleSecret');
        if (!reply.ok) {
            setNotice(reply.error);
            return;
        }
        state.googleSecretSaved = false;
        render('secret-input');
        setNotice('Google client secret removed.');
        scheduleValidate();
    };

    // Asks to save first when there are changes that aren't saved. action names the button, such as Start. Resolves with
    // false when the question is cancelled or the save doesn't go through.
    async function saveBefore(action) {
        if (!isDirty()) {
            return true;
        }
        const choice = await D.choose({
            title: 'Save your changes first?',
            text: 'Calendar padding uses the saved settings. Changes that aren’t saved aren’t used.',
            buttons: [
                { text: 'Cancel', value: 'cancel' },
                { text: action + ' without saving', value: 'skip' },
                { text: 'Save and ' + action.toLowerCase(), value: 'save', kind: 'primary' }
            ],
            focus: 'save',
            cancelValue: 'cancel'
        });
        if (choice === 'skip') {
            return true;
        }
        return choice === 'save' && await save() && !hasEdits();
    }

    ctx.actions.setBackground = async function (enabled) {
        if (enabled && !await saveBefore('Turn on')) {
            return;
        }
        state.backgroundBusy = true;
        render();
        const reply = await B.request('setBackground', { enabled: enabled });
        state.backgroundBusy = false;
        if (reply.ok) {
            state.background = reply;
            setNotice(L.backgroundChangedText(enabled, !!reply.running));
        } else {
            if (reply.available !== undefined) {
                state.background = reply;
                state.backgroundError = null;
            }
            setNotice(reply.error);
        }
        render('background-switch');
        refreshStatus();
    };

    // doneText gives the words for a reply that is ok.
    async function runAction(type, doneText, busyText) {
        state.backgroundBusy = true;
        render();
        if (busyText) {
            setNotice(busyText);
        }
        const reply = await B.request(type);
        state.backgroundBusy = false;
        setNotice(reply.ok ? doneText(reply) : reply.error);
        await refreshBackground();
        render('background-run');
        refreshStatus();
    }

    ctx.actions.start = async function () {
        if (!await saveBefore('Start')) {
            return;
        }
        await runAction('start', function (reply) {
            return reply.running ? 'Calendar padding started.' : 'Calendar padding is starting.';
        }, 'Starting calendar padding…');
    };

    ctx.actions.stop = function () {
        return runAction('stop', function () { return 'Calendar padding stopped.'; }, 'Stopping calendar padding…');
    };

    ctx.actions.removeAll = async function () {
        if (state.removing) {
            return;
        }
        state.removing = true;
        render('remove-all');
        setNotice('Counting the blocks on your calendar…');
        try {
            const counted = await B.request('countBlocks');
            if (!counted.ok) {
                setNotice(counted.error);
                return;
            }
            if (counted.count === 0) {
                setNotice('There are no blocks to remove.');
                return;
            }
            await Promise.all([refreshStatus(), refreshBackground()]);
            const running = !!(state.status && state.status.state === 'running');
            const backgroundOn = !!(state.background && state.background.enabledHere);
            const go = await D.ask({
                title: L.removeQuestion(counted.count),
                text: L.removeConfirmText(running, backgroundOn),
                confirm: L.removeButtonText(counted.count),
                danger: true
            });
            if (!go) {
                setNotice('Nothing was removed.');
                return;
            }
            if (running) {
                setNotice('Stopping calendar padding…');
                const stopped = await B.request('stop');
                if (!stopped.ok) {
                    setNotice(stopped.error);
                    return;
                }
            }
            setNotice('Removing blocks…');
            const removed = await B.request('removeAll');
            setNotice(removed.ok ? L.removedText(removed.count, running, backgroundOn, !!removed.someMayRemain) : removed.error);
        } finally {
            state.removing = false;
            render('remove-all');
            refreshStatus();
            refreshBackground();
        }
    };

    // Asked by the program when the window is closed with unsaved changes.
    async function askBeforeClosing() {
        D.dismissDialog();
        const choice = await D.choose({
            title: 'You have unsaved changes.',
            text: 'Save them before closing the window?',
            buttons: [
                { text: 'Cancel', value: 'cancel' },
                { text: 'Close without saving', value: 'discard', kind: 'danger-link' },
                { text: 'Save', value: 'save', kind: 'primary' }
            ],
            focus: 'save',
            cancelValue: 'cancel'
        });
        if (choice === 'discard' || (choice === 'save' && await save() && !hasEdits())) {
            dirtyReports = dirtyReports.then(function () { return B.request('close'); });
            return;
        }
        reportDirty(true);
    }

    // Starting up.

    // Stops links and files dropped on the window from opening in it. Text can still be dropped into a text box.
    function refuseDrop(e) {
        const files = !!e.dataTransfer && Array.prototype.indexOf.call(e.dataTransfer.types || [], 'Files') >= 0;
        if (files || !D.isTextInput(e.target)) {
            e.preventDefault();
        }
    }

    async function start() {
        doc.addEventListener('dragover', refuseDrop);
        doc.addEventListener('drop', refuseDrop);
        doc.getElementById('save').addEventListener('click', function () { save(); });
        B.on('closeRequested', askBeforeClosing);
        doc.addEventListener('focusout', function () {
            setTimeout(function () {
                if (pendingRender && !typingInContent()) {
                    render();
                }
            }, 0);
        });
        doc.addEventListener('keydown', function (e) {
            if ((e.ctrlKey || e.metaKey) && (e.key === 's' || e.key === 'S')) {
                e.preventDefault();
                if (!D.dialogOpen()) {
                    save();
                }
            }
        });
        await B.request('ready');
        await reload();
        await Promise.all([refreshStatus(), refreshSignedIn(), refreshBackground(), loadZones()]);
        render();
        await B.request('done');
        setInterval(function () {
            refreshStatus();
            refreshBackground();
        }, STATUS_EVERY_MS);
    }

    start();
})(window);
