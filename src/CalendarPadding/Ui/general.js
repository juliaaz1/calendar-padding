// The General section: time zone, timing, which events get padding, running in the background, files, advanced settings and Remove all.
(function (root) {
    'use strict';

    const L = root.PadLogic;
    const D = root.PadDom;
    const h = D.h;

    function render(ctx) {
        return h('div', null, [
            h('h1', { class: 'spaced', text: 'General' }),
            h('div', { class: 'form-column' }, [
                timeZone(ctx),
                h('div', { class: 'field-row' }, [
                    D.field({
                        label: 'Look ahead (days)', key: 'horizon', path: 'horizonDays', inputmode: 'numeric', width: 'number-wide',
                        value: ctx.state.doc.horizonDays == null ? 60 : ctx.state.doc.horizonDays,
                        oninput: function (e) { ctx.number('horizonDays', e.target.value, function (d, v) { d.horizonDays = v; }); }
                    }),
                    D.field({
                        label: 'Check for changes every (minutes)', key: 'poll', path: 'pollMinutes', inputmode: 'numeric', width: 'number-wide',
                        value: ctx.state.doc.pollMinutes == null ? 1 : ctx.state.doc.pollMinutes,
                        oninput: function (e) { ctx.number('pollMinutes', e.target.value, function (d, v) { d.pollMinutes = v; }); }
                    })
                ]),
                showAs(ctx),
                background(ctx),
                files(ctx),
                advanced(ctx),
                removeAll(ctx)
            ])
        ]);
    }

    function timeZone(ctx) {
        const s = ctx.state;
        const listId = D.newId('z');
        const currentId = listId + '-current';
        const errorId = listId + '-error';
        const current = h('span', { class: 'zone-current', id: currentId });
        const list = h('select', {
            id: listId,
            class: 'input zone-list',
            size: '7',
            key: 'zone-list',
            'data-path': 'timeZone',
            'aria-describedby': currentId + ' ' + errorId,
            onchange: function (e) {
                const value = e.target.value;
                ctx.edit(function (d) { d.timeZone = value; });
            }
        });
        function zoneText(id) {
            const zone = (s.zones || []).find(function (z) { return z.id === id; });
            return zone ? L.zoneLabel(zone) + ', ' + zone.id : id;
        }
        function fill() {
            const selected = s.doc.timeZone || '';
            const zones = L.filterZones(s.zones || [], s.zoneQuery);
            const known = (s.zones || []).some(function (z) { return z.id === selected; });
            const options = (!known && selected ? [{ id: selected, label: selected }] : [])
                .concat(zones.map(function (z) { return { id: z.id, label: L.zoneLabel(z) }; }));
            list.textContent = '';
            options.forEach(function (o) { list.appendChild(h('option', { value: o.id, text: o.label })); });
            list.value = selected;
        }
        ctx.live(function () {
            current.textContent = s.doc.timeZone ? 'Now: ' + zoneText(s.doc.timeZone) : 'No time zone picked yet.';
        });
        fill();
        const searchId = D.newId('q');
        if (s.zonesError) {
            return h('div', { class: 'field' }, [
                h('span', { class: 'field-label', text: 'Time zone' }),
                current,
                h('p', { class: 'notice', text: 'The list of time zones couldn’t be loaded, so the time zone can’t be changed right now. Close the window and open it again to try again.' }),
                D.errorSlot('timeZone', errorId)
            ]);
        }
        return h('div', { class: 'field' }, [
            h('label', { class: 'field-label', for: listId, text: 'Time zone' }),
            current,
            h('label', { class: 'visually-hidden', for: searchId, text: 'Search time zones' }),
            h('input', {
                id: searchId,
                type: 'search',
                class: 'input w-full',
                key: 'zone-search',
                value: s.zoneQuery || '',
                placeholder: 'Search by city or UTC offset',
                autocomplete: 'off',
                spellcheck: 'false',
                'aria-controls': listId,
                oninput: function (e) {
                    s.zoneQuery = e.target.value;
                    fill();
                }
            }),
            list,
            D.errorSlot('timeZone', errorId)
        ]);
    }

    function showAs(ctx) {
        const s = ctx.state;
        return h('fieldset', { class: 'plain-fieldset' }, [
            h('legend', { class: 'field-label', text: 'Pad events that show as' }),
            h('div', { class: 'checks' }, L.SHOW_AS.map(function (option) {
                return D.checkbox({
                    key: 'show-' + option.value,
                    label: option.label,
                    checked: L.showAsChecked(s.doc.padShowAs, option.value),
                    onchange: function (e) {
                        const on = e.target.checked;
                        ctx.edit(function (d) { d.padShowAs = L.toggleShowAs(d.padShowAs, option.value, on); });
                    }
                });
            })),
            D.errorSlot('padShowAs')
        ]);
    }

    function background(ctx) {
        const s = ctx.state;
        const bg = s.background;
        const children = [h('h2', { id: 'background-title', text: 'Run in the background' })];
        if (!bg) {
            children.push(h('p', { class: 'card-text', text: s.backgroundError || 'Checking…' }));
            return h('section', { class: 'subsection', 'aria-labelledby': 'background-title' }, children);
        }
        const labelId = D.newId('b');
        const reasonId = labelId + '-reason';
        const busy = s.backgroundBusy;
        children.push(h('p', { class: 'card-text', text: 'When this is on, calendar padding runs now and each time you sign in, and checks your calendars while this window is closed. Turning it off stops it.' }));
        if (!bg.available) {
            children.push(h('p', { class: 'notice', id: reasonId, text: bg.reason }));
        }
        const otherCopy = L.otherCopyText(bg);
        if (otherCopy) {
            children.push(h('p', { class: 'notice', text: otherCopy }));
        }
        children.push(h('div', { class: 'switch-line' }, [
            h('button', {
                type: 'button',
                role: 'switch',
                class: 'switch',
                key: 'background-switch',
                'aria-checked': String(!!bg.enabledHere),
                'aria-labelledby': labelId,
                'aria-describedby': bg.available ? null : reasonId,
                disabled: !bg.available || busy,
                onclick: function () { ctx.actions.setBackground(!bg.enabledHere); }
            }, h('span', { class: 'switch-knob' })),
            h('span', { id: labelId, class: 'switch-label', text: 'Run now and each time I sign in to this computer' })
        ]));
        children.push(h('div', { class: 'run-line' }, [
            h('span', { class: 'run-state', text: bg.running ? 'Running now.' : 'Not running now.' }),
            bg.running
                ? D.button({ text: 'Stop', key: 'background-run', disabled: !bg.startAvailable || busy, onclick: function () { ctx.actions.stop(); } })
                : D.button({ text: 'Start', kind: 'outline', key: 'background-run', disabled: !bg.startAvailable || busy, onclick: function () { ctx.actions.start(); } })
        ]));
        return h('section', { class: 'subsection', 'aria-labelledby': 'background-title' }, children);
    }

    function files(ctx) {
        const paths = ctx.state.paths || {};
        return h('section', { class: 'subsection', 'aria-labelledby': 'files-title' }, [
            h('h2', { id: 'files-title', text: 'Files' }),
            h('dl', { class: 'files' }, [
                h('dt', { text: 'Settings file' }),
                h('dd', { class: 'path', text: paths.settingsFile || '' }),
                h('dt', { text: 'Data folder (saved sign-ins and status)' }),
                h('dd', { class: 'path', text: paths.dataFolder || '' })
            ])
        ]);
    }

    function advanced(ctx) {
        const s = ctx.state;
        const text = function (label, key, prop, fallback, hint) {
            return D.field({
                label: label, key: 'adv-' + key, path: prop, width: 'name', hint: hint,
                value: s.doc[prop] == null ? fallback : s.doc[prop],
                oninput: function (e) {
                    const value = e.target.value;
                    ctx.edit(function (d) { d[prop] = value === '' ? null : value; });
                }
            });
        };
        const hasError = s.errors.some(function (e) {
            return ['blockCategory', 'noPaddingCategory', 'padCategoryPrefix', 'mirrorSubject'].indexOf(e.path) >= 0;
        });
        const details = h('details', { class: 'subsection advanced', open: s.advancedOpen || hasError }, [
            h('summary', { key: 'advanced', text: 'Advanced' }),
            h('div', { class: 'form-column inner' }, [
                text('Block category', 'block', 'blockCategory', 'Padding', 'The Outlook category on every block this app adds.'),
                text('No-padding category', 'nopad', 'noPaddingCategory', 'No padding', 'Events in this category get no padding.'),
                text('Padding category prefix', 'prefix', 'padCategoryPrefix', 'Pad',
                    'Start of a category that sets padding for one event. For example, Pad 15/30 adds 15 minutes before and 30 after.'),
                text('Name of copied events', 'mirror', 'mirrorSubject', 'Busy', 'The name of the Busy blocks copied from your other calendars.')
            ])
        ]);
        details.addEventListener('toggle', function () { s.advancedOpen = details.open; });
        return details;
    }

    function removeAll(ctx) {
        return h('section', { class: 'subsection', 'aria-labelledby': 'remove-title' }, [
            h('h2', { id: 'remove-title', text: 'Remove all blocks' }),
            h('p', { class: 'card-text', text: 'Deletes every block this app added to your calendar. Your own events stay as they are.' }),
            D.button({ text: 'Remove all blocks', kind: 'danger-outline', key: 'remove-all', disabled: ctx.state.removing, onclick: function () { ctx.actions.removeAll(); } })
        ]);
    }

    root.PadViews = root.PadViews || {};
    root.PadViews.general = render;
})(window);
