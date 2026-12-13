// Page logic with no DOM access: rule and list editing, the document sent to the service, and the words shown.
(function (root) {
    'use strict';

    const MIN_PADDING = 0;
    const MAX_PADDING = 720;
    const PADDING_STEP = 5;
    const MAX_KEEP_FREE = 10;
    const STRIP_MAX_PX = 150;
    const STRIP_PX_PER_MINUTE = 2.6;
    const MAX_WHOLE_NUMBER = 1000000;
    const MINUTE_MS = 60000;
    const HOUR_MS = 3600000;
    const DAY_MS = 86400000;

    // The key of the work calendar, as the service names it.
    const WORK_KEY = 'work';

    const DAYS = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'];
    const DAY_NAMES = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'];
    const WORKDAYS = DAYS.slice(0, 5);

    const SHOW_AS = [
        { value: 'Busy', label: 'Busy' },
        { value: 'OutOfOffice', label: 'Out of office' },
        { value: 'Tentative', label: 'Tentative' },
        { value: 'WorkingElsewhere', label: 'Working elsewhere' },
        { value: 'Free', label: 'Free' }
    ];
    const DEFAULT_SHOW_AS = ['Busy', 'OutOfOffice'];

    const MATCH_FIELDS = { title: 'titleContains', category: 'categoryEquals', location: 'locationContains' };
    const RULE_KINDS = [
        { value: 'meetings', label: 'Any meeting with other people' },
        { value: 'title', label: 'Title contains' },
        { value: 'category', label: 'Outlook category is' },
        { value: 'location', label: 'Location contains' }
    ];
    const COUNT_KINDS = [
        { value: 'meetings', label: 'Meetings with other people' },
        { value: 'title', label: 'Events whose title contains' },
        { value: 'category', label: 'Events in the Outlook category' },
        { value: 'location', label: 'Events whose location contains' }
    ];
    const TEXT_LABELS = { title: 'Text in the title', category: 'Category name', location: 'Text in the location' };

    const CALENDAR_TYPES = [
        { value: 'Outlook', label: 'Outlook.com or Microsoft 365', signIn: true },
        { value: 'Google', label: 'Google Calendar', signIn: true },
        { value: 'CalDav', label: 'CalDAV, such as iCloud or Fastmail', signIn: false },
        { value: 'Ics', label: 'Calendar link (.ics)', signIn: false }
    ];

    const SECTIONS = [
        { id: 'rules', label: 'Padding rules' },
        { id: 'limits', label: 'Busy days' },
        { id: 'calendars', label: 'Calendars' },
        { id: 'general', label: 'General' }
    ];

    // Matching: a rule or a countWhen matches by meetings, title, category or location.
    function matchKind(match) {
        if (!match || match.meetings === true) {
            return 'meetings';
        }
        if (match.titleContains != null) {
            return 'title';
        }
        if (match.categoryEquals != null) {
            return 'category';
        }
        if (match.locationContains != null) {
            return 'location';
        }
        return 'title';
    }

    function matchText(match) {
        const kind = matchKind(match);
        return kind === 'meetings' ? '' : (match[MATCH_FIELDS[kind]] || '');
    }

    // Returns a copy of match that uses kind and keeps its text.
    function withMatchKind(match, kind) {
        const text = matchText(match);
        const copy = Object.assign({}, match);
        delete copy.meetings;
        delete copy.titleContains;
        delete copy.categoryEquals;
        delete copy.locationContains;
        if (kind === 'meetings') {
            copy.meetings = true;
        } else {
            copy[MATCH_FIELDS[kind]] = text;
        }
        return copy;
    }

    function withMatchText(match, text) {
        const kind = matchKind(match);
        if (kind === 'meetings') {
            return Object.assign({}, match);
        }
        const copy = Object.assign({}, match);
        copy[MATCH_FIELDS[kind]] = text;
        return copy;
    }

    // True when every event later matches is also matched by earlier. Text matches ignore case, as the service does.
    function matchCovers(earlier, later) {
        const kind = matchKind(earlier);
        if (kind !== matchKind(later)) {
            return false;
        }
        if (kind === 'meetings') {
            return true;
        }
        const first = matchText(earlier).toLowerCase();
        const second = matchText(later).toLowerCase();
        if (first.trim() === '' || second.trim() === '') {
            return false;
        }
        return kind === 'category' ? first === second : second.indexOf(first) >= 0;
    }

    // True when a rule above rules[index] matches every event it matches, so it never applies.
    function ruleShadowed(rules, index) {
        return rules.slice(0, index).some(function (rule) { return matchCovers(rule, rules[index]); });
    }

    function textLabel(kind) {
        return TEXT_LABELS[kind] || '';
    }

    function describeRule(rule) {
        const kind = matchKind(rule);
        const text = matchText(rule) || '…';
        if (kind === 'meetings') {
            return 'Any meeting with other people';
        }
        if (kind === 'category') {
            return 'Outlook category is ' + text;
        }
        if (kind === 'location') {
            return 'Location contains “' + text + '”';
        }
        return 'Title contains “' + text + '”';
    }

    function eventName(rule) {
        return matchKind(rule) === 'meetings' ? 'Meeting' : (matchText(rule) || 'Event');
    }

    // Before and after minutes and labels, with the defaults filled in for values a rule leaves out.
    function effectivePadding(rule, defaults) {
        const d = defaults || {};
        const label = d.label || 'Padding';
        return {
            before: numberOr(rule.before, numberOr(d.before, 0)),
            after: numberOr(rule.after, numberOr(d.after, 0)),
            labelBefore: rule.labelBefore || label,
            labelAfter: rule.labelAfter || label
        };
    }

    function numberOr(value, fallback) {
        return typeof value === 'number' && isFinite(value) ? value : fallback;
    }

    function sideText(minutes, label, when) {
        return minutes > 0 ? label + ' ' + minutes + ' min ' + when : 'Nothing ' + when;
    }

    function ruleSummary(rule, defaults) {
        const p = effectivePadding(rule, defaults);
        return sideText(p.before, p.labelBefore, 'before') + ', ' + sideText(p.after, p.labelAfter, 'after');
    }

    function defaultSummary(defaults) {
        const d = defaults || {};
        const before = numberOr(d.before, 0);
        const after = numberOr(d.after, 0);
        if (before <= 0 && after <= 0) {
            return 'No padding';
        }
        const label = d.label || 'Padding';
        return sideText(before, label, 'before') + ', ' + sideText(after, label, 'after');
    }

    function stripWidth(minutes) {
        return Math.max(0, Math.min(STRIP_MAX_PX, Math.round(numberOr(minutes, 0) * STRIP_PX_PER_MINUTE)));
    }

    // One press of the - or + button: 5 minutes, kept between 0 and 720.
    function stepMinutes(value, direction) {
        const start = numberOr(value, 0);
        return Math.max(MIN_PADDING, Math.min(MAX_PADDING, start + direction * PADDING_STEP));
    }

    // Returns a new list with the item at index moved by offset, or the same list when it can't move.
    function moveItem(list, index, offset) {
        const target = index + offset;
        if (index < 0 || index >= list.length || target < 0 || target >= list.length) {
            return list;
        }
        const copy = list.slice();
        const item = copy.splice(index, 1)[0];
        copy.splice(target, 0, item);
        return copy;
    }

    function removeItem(list, index) {
        return list.filter(function (_, i) { return i !== index; });
    }

    function newRule() {
        return { titleContains: '', before: 15, after: 15 };
    }

    function canAddKeepFree(list) {
        return (list || []).length < MAX_KEEP_FREE;
    }

    function addKeepFree(list) {
        const current = list || [];
        if (!canAddKeepFree(current)) {
            return current;
        }
        return current.concat([{ label: 'Lunch', days: WORKDAYS.slice(), from: '11:30', to: '14:00', minutes: 60 }]);
    }

    // The days a keep-free entry uses. Left out, it means Monday to Friday.
    function keepFreeDays(entry) {
        return entry.days == null ? WORKDAYS.slice() : entry.days.slice();
    }

    function hasDay(days, day) {
        return days.some(function (d) { return String(d).toLowerCase() === day.toLowerCase(); });
    }

    function toggleDay(days, day) {
        const current = days == null ? WORKDAYS.slice() : days;
        const on = hasDay(current, day);
        return DAYS.filter(function (d) { return d === day ? !on : hasDay(current, d); });
    }

    // A time in HH:mm form written the way this computer shows times, as the time boxes do, such as 02:00 PM or 14:00.
    // Other text is returned as it is.
    function timeText(text) {
        const m = /^(\d{2}):(\d{2})$/.exec(String(text == null ? '' : text));
        if (!m) {
            return text;
        }
        return new Date(2000, 0, 1, Number(m[1]), Number(m[2])).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
    }

    function keepFreeSummary(entry) {
        const from = entry.from ? timeText(entry.from) : '…';
        const to = entry.to ? timeText(entry.to) : '…';
        if (typeof entry.minutes === 'number') {
            const at = entry.prefer ? ', at ' + timeText(entry.prefer) + ' if it can' : '';
            return 'Keep ' + entry.minutes + ' minutes free between ' + from + ' and ' + to + at;
        }
        return 'Keep ' + from + ' to ' + to + ' free';
    }

    function newDailyLimit() {
        return { max: 4, dayStart: '08:00', dayEnd: '18:00', label: 'Fully booked' };
    }

    function countKind(limit) {
        return limit && limit.countWhen ? matchKind(limit.countWhen) : 'meetings';
    }

    // Returns a copy of the daily limit that counts by kind. Counting meetings leaves countWhen out.
    function withCountKind(limit, kind) {
        const copy = Object.assign({}, limit);
        if (kind === 'meetings') {
            delete copy.countWhen;
        } else {
            copy.countWhen = withMatchKind(copy.countWhen || {}, kind);
        }
        return copy;
    }

    function showAsChecked(padShowAs, value) {
        const list = padShowAs == null ? DEFAULT_SHOW_AS : padShowAs;
        return hasDay(list, value);
    }

    // Returns the new padShowAs list with value turned on or off. Values the page has no box for are kept.
    function toggleShowAs(padShowAs, value, on) {
        const list = padShowAs == null ? DEFAULT_SHOW_AS.slice() : padShowAs.slice();
        const known = SHOW_AS.map(function (s) { return s.value.toLowerCase(); });
        const kept = list.filter(function (v) { return known.indexOf(String(v).toLowerCase()) < 0; });
        const picked = SHOW_AS
            .map(function (s) { return s.value; })
            .filter(function (v) { return v.toLowerCase() === value.toLowerCase() ? on : hasDay(list, v); });
        return picked.concat(kept);
    }

    function calendarType(value) {
        const text = String(value || '').toLowerCase();
        return CALENDAR_TYPES.find(function (t) { return t.value.toLowerCase() === text; }) || null;
    }

    function calendarKindText(type) {
        const found = calendarType(type);
        return found ? found.label : 'Pick a type';
    }

    function newCalendar(calendars) {
        const keys = (calendars || []).map(function (c) { return String(c.key || '').toLowerCase(); });
        let key = 'personal';
        for (let n = 2; keys.indexOf(key) >= 0; n++) {
            key = 'personal-' + n;
        }
        return { key: key, type: 'Outlook' };
    }

    // Returns a copy of the calendar with the new type and without the settings that type can't use.
    function withCalendarType(calendar, type) {
        const copy = Object.assign({}, calendar, { type: type });
        const found = calendarType(type);
        if (found && found.signIn) {
            delete copy.urlEnv;
            delete copy.usernameEnv;
            delete copy.passwordEnv;
            delete copy.email;
        } else {
            delete copy.calendarId;
            if (found && found.value === 'Ics') {
                delete copy.usernameEnv;
                delete copy.passwordEnv;
            }
        }
        return copy;
    }

    // Reads a whole number typed in a box. Blank gives null; anything else that isn't a whole number gives NaN.
    function parseWholeNumber(text) {
        const trimmed = String(text == null ? '' : text).trim();
        if (trimmed === '') {
            return null;
        }
        if (!/^-?\d+$/.test(trimmed)) {
            return NaN;
        }
        const value = parseInt(trimmed, 10);
        return Math.abs(value) > MAX_WHOLE_NUMBER ? NaN : value;
    }

    // Sections kept when empty.
    const KEEP_EMPTY = ['dailyLimit', 'countWhen'];

    // The settings as the service reads them: page-only keys, blank text and empty sections are left out.
    function buildDocument(doc) {
        return clean(doc || {});
    }

    // JSON text of value with object keys in sorted order, so equal settings give equal text.
    function canonical(value) {
        return JSON.stringify(sortKeys(value));
    }

    function sortKeys(value) {
        if (Array.isArray(value)) {
            return value.map(sortKeys);
        }
        if (value && typeof value === 'object') {
            const sorted = {};
            Object.keys(value).sort().forEach(function (key) { sorted[key] = sortKeys(value[key]); });
            return sorted;
        }
        return value;
    }

    function clean(value) {
        if (Array.isArray(value)) {
            return value.map(function (item) {
                const c = clean(item);
                return c === undefined ? {} : c;
            });
        }
        if (value && typeof value === 'object') {
            const result = {};
            Object.keys(value).forEach(function (key) {
                if (key.charAt(0) === '_') {
                    return;
                }
                const c = clean(value[key]);
                if (c === undefined) {
                    return;
                }
                if (!Array.isArray(c) && typeof c === 'object' && Object.keys(c).length === 0 && KEEP_EMPTY.indexOf(key) < 0) {
                    return;
                }
                result[key] = c;
            });
            return result;
        }
        if (typeof value === 'string') {
            return value.trim() === '' ? undefined : value;
        }
        if (typeof value === 'number') {
            return isFinite(value) ? value : undefined;
        }
        return value == null ? undefined : value;
    }

    function sectionOf(path) {
        const head = String(path || '').split(/[.[]/)[0];
        if (head === 'rules' || head === 'defaultPadding') {
            return 'rules';
        }
        if (head === 'dailyLimit' || head === 'keepFree') {
            return 'limits';
        }
        if (head === 'extraCalendars' || head === 'connection') {
            return 'calendars';
        }
        return head === '' ? '' : 'general';
    }

    const FRIENDLY = [
        [/^keepFree lists \d+ rules but allows at most (\d+)\.$/, function (m) { return 'You can keep up to ' + m[1] + ' times free. Remove some.'; }],
        [/\.prefer must be between (\S+) and (\S+)\.$/, function (m) { return 'Pick a time from ' + timeText(m[1]) + ' to ' + timeText(m[2]) + '.'; }],
        [/ is -?\d+ but must be between (-?\d+) and (-?\d+)\.$/, function (m) { return 'Use a number from ' + m[1] + ' to ' + m[2] + '.'; }],
        [/^timeZone is required\.$/, function () { return 'Pick a time zone.'; }],
        [/ is not a known IANA time zone\.$/, function () { return 'Pick a time zone from the list.'; }],
        [/ is required\.$/, function () { return 'Fill this in.'; }],
        [/ must not be empty\.$/, function () { return 'Fill this in.'; }],
        [/ is not a time in HH:mm form\.$/, function () { return 'Enter a time such as ' + timeText('09:30') + '.'; }],
        [/ must be after \S+\.$/, function () { return 'Pick a time after the start.'; }],
        [/\.prefer needs minutes\.$/, function () { return 'Set how long to keep free before picking a preferred start.'; }],
        [/ needs one of titleContains/, function () { return 'Choose what to match and enter its text.'; }],
        [/ must use only one of titleContains/, function () { return 'Match only one thing.'; }],
        [/\.meetings can only be true\./, function () { return 'Choose what to match.'; }],
        [/^padShowAs must list at least one status\.$/, function () { return 'Pick at least one.'; }],
        [/^padShowAs value '(.*)' is not one of/, function (m) { return '“' + m[1] + '” isn’t a status this app knows. Pick from the list.'; }],
        [/ must list at least one day\.$/, function () { return 'Pick at least one day.'; }],
        [/ lists '(.*)' more than once\.$/, function (m) { return m[1] + ' is listed twice. Pick each day once.'; }],
        [/\.days value '(.*)' is not one of/, function (m) { return '“' + m[1] + '” isn’t a day. Pick days with the buttons.'; }],
        [/^An extra calendar has no key\.$/, function () { return 'Give this calendar a name.'; }],
        [/^extraCalendars '.*' may only use letters, digits/, function () { return 'Use only letters, digits, - and _ in the name.'; }],
        [/^extraCalendars '.*' must not start with '-'\.$/, function () { return 'Start the name with a letter, a digit or _.'; }],
        [/^extraCalendars '.*' uses the reserved key '(.*)'\.$/, function (m) { return 'The name ' + m[1] + ' belongs to your work calendar. Pick another name.'; }],
        [/^extraCalendars '.*' is listed more than once\.$/, function () { return 'Another calendar has this name. Pick another name.'; }],
        [/^extraCalendars '.*' type '.*' is not one of/, function () { return 'Pick a calendar type.'; }],
        [/^extraCalendars '.*' of type \w+ needs urlEnv\.$/, function () { return 'Enter the environment variable that holds the calendar’s address.'; }],
        [/^extraCalendars '.*' of type \w+ needs usernameEnv and passwordEnv\.$/, function () { return 'Enter the environment variables that hold the user name and password.'; }],
        [/^extraCalendars '.*' of type \w+ cannot use email\./, function () { return 'Only CalDAV calendars and calendar links use an email address. Clear it.'; }]
    ];

    // The words shown next to a field for a settings error. Errors with no plain version are shown as they are.
    function friendlyError(message) {
        const text = String(message || '');
        for (let i = 0; i < FRIENDLY.length; i++) {
            const m = FRIENDLY[i][0].exec(text);
            if (m) {
                return FRIENDLY[i][1](m);
            }
        }
        return text;
    }

    // True when an error at errorPath belongs to the field at path or to something inside it.
    function errorIsUnder(errorPath, path) {
        if (errorPath === path) {
            return true;
        }
        return errorPath.indexOf(path) === 0 && (errorPath.charAt(path.length) === '.' || errorPath.charAt(path.length) === '[');
    }

    function timeAgo(ms) {
        const elapsed = Math.max(0, ms);
        if (elapsed < MINUTE_MS) {
            return 'less than a minute ago';
        }
        if (elapsed < HOUR_MS) {
            const minutes = Math.floor(elapsed / MINUTE_MS);
            return minutes === 1 ? '1 minute ago' : minutes + ' minutes ago';
        }
        if (elapsed < 2 * DAY_MS) {
            const hours = Math.floor(elapsed / HOUR_MS);
            return hours === 1 ? '1 hour ago' : hours + ' hours ago';
        }
        return Math.floor(elapsed / DAY_MS) + ' days ago';
    }

    // The service line in the title bar. tone is ok, bad or off. A last check older than the stale limit (the longer of two polls and five minutes) counts as not running.
    // A service that isn't running while Run in the background is on reads as bad, unless a settings or check error says why.
    function statusLine(status, nowMs) {
        if (!status) {
            return { tone: 'off', text: 'Checking whether calendar padding is running.' };
        }
        if (status.folderError) {
            return { tone: 'bad', text: status.folderError };
        }
        const last = status.lastCheckUtc ? Date.parse(status.lastCheckUtc) : NaN;
        const hasCheck = !isNaN(last);
        const running = status.state === 'running' && !(status.stale && hasCheck);
        const prefix = running ? 'Running.' : 'Not running.';
        if (status.settingsError) {
            return { tone: 'bad', text: prefix + ' Your saved settings are not in use: ' + status.settingsError };
        }
        if (!running && status.backgroundOn && status.lastCheckOk !== false) {
            return { tone: 'bad', text: 'Run in the background is on, but calendar padding isn’t running. Press Start under General.' };
        }
        if (status.signedInSinceCheck || status.settingsSavedSinceCheck) {
            const done = status.signedInSinceCheck ? ' Signed in.' : ' Settings saved.';
            return running
                ? { tone: 'ok', text: prefix + done + ' Waiting for the next check.' }
                : { tone: 'off', text: prefix + done };
        }
        if (status.lastCheckOk === false) {
            const reason = status.lastCheckError ? 'Last check failed: ' + status.lastCheckError : 'Last check failed.';
            return { tone: 'bad', text: prefix + ' ' + reason };
        }
        const lastText = hasCheck ? ' Last check ' + timeAgo(nowMs - last) + '.' : '';
        if (running) {
            return { tone: 'ok', text: prefix + (lastText || ' Waiting for the first check.') };
        }
        return { tone: 'off', text: prefix + lastText };
    }

    const SIGN_IN_AGAIN_STATES = ['expired', 'mismatch', 'unusable'];

    // What a calendar's sign-in shows: its status text, whether that reads as fine, and its button: signIn, signInAgain or
    // signOut. null for a calendar without a sign-in.
    function signInView(entry) {
        if (!entry || entry.state === 'notNeeded') {
            return null;
        }
        switch (entry.state) {
            case 'signedIn':
                return { text: 'Signed in', ok: true, button: 'signOut' };
            case 'expired':
                return { text: 'Sign-in expired', ok: false, button: 'signInAgain' };
            case 'mismatch':
                return { text: 'Made for a different app or tenant', ok: false, button: 'signInAgain' };
            case 'unusable':
                return { text: 'Sign-in could not be used', ok: false, button: 'signInAgain' };
            default:
                return { text: 'Not signed in', ok: false, button: 'signIn' };
        }
    }

    function signInName(entry) {
        return entry.key.toLowerCase() === WORK_KEY ? 'your work calendar' : entry.key;
    }

    // The notice at the top of every page: the work calendar when it isn't signed in, or else the first calendar whose saved
    // sign-in the last check couldn't use, work first. null when no sign-in needs doing.
    function signInNotice(calendars) {
        const list = calendars || [];
        const work = list.find(function (c) { return c.key.toLowerCase() === WORK_KEY; }) || null;
        if (work && work.state === 'signedOut') {
            return { key: work.key, text: 'Sign in to your work calendar to start padding.', button: 'Sign in' };
        }
        const entry = [work].concat(list.filter(function (c) { return c !== work; }))
            .find(function (c) { return c && SIGN_IN_AGAIN_STATES.indexOf(c.state) >= 0; });
        if (!entry) {
            return null;
        }
        const name = signInName(entry);
        const text = entry.state === 'expired' ? 'Sign-in expired for ' + name + '.'
            : entry.state === 'mismatch' ? 'The saved sign-in for ' + name + ' was made for a different app or tenant. Sign in again.'
            : 'The saved sign-in for ' + name + ' could not be used. Sign in again.';
        return { key: entry.key, text: text, button: 'Sign in again' };
    }

    // The note under a connection field whose value is set by an environment variable. value is left out for the secret.
    function environmentNote(item) {
        if (!item) {
            return null;
        }
        return {
            text: 'Set on this computer by ' + item.variable + '. It is used instead of the value here.',
            value: item.value ? 'In use: ' + item.value : null
        };
    }

    function removeQuestion(count) {
        return 'Remove ' + count + (count === 1 ? ' block' : ' blocks') + ' from your calendar?';
    }

    function removeButtonText(count) {
        return 'Remove ' + count + (count === 1 ? ' block' : ' blocks');
    }

    const COME_BACK = 'The blocks come back at the next check unless Run in the background is turned off.';

    // The text of the Remove all question. running: the service runs now. backgroundOn: Run in the background is on for this copy.
    function removeConfirmText(running, backgroundOn) {
        const parts = [];
        if (running) {
            parts.push('Calendar padding is running and would add them back, so it is stopped first.');
        }
        if (backgroundOn) {
            parts.push(COME_BACK);
        }
        parts.push('Your own events stay as they are.');
        return parts.join(' ');
    }

    // The result of Remove all. stopped is true when the service was stopped first. someMayRemain is true when the
    // calendar was not read completely.
    function removedText(count, stopped, backgroundOn, someMayRemain) {
        const removed = (count === 1 ? 'Removed 1 block.' : 'Removed ' + count + ' blocks.') +
            (someMayRemain ? ' Your calendar could not be read completely, so some blocks may remain. Select Remove all blocks again.' : '');
        if (backgroundOn) {
            return removed + (stopped ? ' Calendar padding is stopped. ' : ' ') + COME_BACK;
        }
        return stopped ? removed + ' Calendar padding is stopped. Start it again when you’re ready.' : removed;
    }

    // The words after Run in the background was turned on or off. running: whether the service runs now.
    function backgroundChangedText(enabled, running) {
        if (enabled) {
            return running
                ? 'Calendar padding is running and starts each time you sign in.'
                : 'Calendar padding starts each time you sign in, but it isn’t running now.';
        }
        return running
            ? 'Calendar padding no longer starts when you sign in, but it’s still running. Press Stop to stop it.'
            : 'Calendar padding stopped and no longer starts when you sign in.';
    }

    // The note shown when the sign-in entry starts another copy of the program, or null.
    function otherCopyText(background) {
        if (!background || !background.enabled || background.enabledHere) {
            return null;
        }
        const where = background.otherPath ? 'Run in the background is set for another copy at ' + background.otherPath + '.'
            : 'Run in the background is set for another copy.';
        return where + ' Turning it on here sets it for this copy.';
    }

    function zoneLabel(zone) {
        return zone.city + ' (' + zone.offset + ')';
    }

    // Zones whose city, id or offset has every word of the query.
    function filterZones(zones, query) {
        const words = String(query || '').toLowerCase().replace(/_/g, ' ').split(/\s+/).filter(Boolean);
        if (words.length === 0) {
            return zones;
        }
        return zones.filter(function (zone) {
            const hay = (zone.city + ' ' + zone.id.replace(/_/g, ' ') + ' ' + zone.offset).toLowerCase();
            return words.every(function (w) { return hay.indexOf(w) >= 0; });
        });
    }

    root.PadLogic = {
        WORK_KEY: WORK_KEY,
        MIN_PADDING: MIN_PADDING,
        MAX_PADDING: MAX_PADDING,
        MAX_KEEP_FREE: MAX_KEEP_FREE,
        DAYS: DAYS,
        DAY_NAMES: DAY_NAMES,
        SHOW_AS: SHOW_AS,
        RULE_KINDS: RULE_KINDS,
        COUNT_KINDS: COUNT_KINDS,
        CALENDAR_TYPES: CALENDAR_TYPES,
        SECTIONS: SECTIONS,
        matchKind: matchKind,
        matchText: matchText,
        withMatchKind: withMatchKind,
        withMatchText: withMatchText,
        ruleShadowed: ruleShadowed,
        textLabel: textLabel,
        describeRule: describeRule,
        eventName: eventName,
        effectivePadding: effectivePadding,
        ruleSummary: ruleSummary,
        defaultSummary: defaultSummary,
        stripWidth: stripWidth,
        stepMinutes: stepMinutes,
        moveItem: moveItem,
        removeItem: removeItem,
        newRule: newRule,
        canAddKeepFree: canAddKeepFree,
        addKeepFree: addKeepFree,
        keepFreeDays: keepFreeDays,
        hasDay: hasDay,
        toggleDay: toggleDay,
        timeText: timeText,
        keepFreeSummary: keepFreeSummary,
        newDailyLimit: newDailyLimit,
        countKind: countKind,
        withCountKind: withCountKind,
        showAsChecked: showAsChecked,
        toggleShowAs: toggleShowAs,
        calendarType: calendarType,
        calendarKindText: calendarKindText,
        newCalendar: newCalendar,
        withCalendarType: withCalendarType,
        parseWholeNumber: parseWholeNumber,
        buildDocument: buildDocument,
        canonical: canonical,
        sectionOf: sectionOf,
        friendlyError: friendlyError,
        errorIsUnder: errorIsUnder,
        timeAgo: timeAgo,
        statusLine: statusLine,
        signInView: signInView,
        signInNotice: signInNotice,
        environmentNote: environmentNote,
        removeQuestion: removeQuestion,
        removeButtonText: removeButtonText,
        removedText: removedText,
        removeConfirmText: removeConfirmText,
        backgroundChangedText: backgroundChangedText,
        otherCopyText: otherCopyText,
        zoneLabel: zoneLabel,
        filterZones: filterZones
    };
})(typeof window !== 'undefined' ? window : globalThis);
