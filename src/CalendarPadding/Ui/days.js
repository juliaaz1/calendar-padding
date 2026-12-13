// The Busy days section: the daily limit and the times to keep free.
(function (root) {
    'use strict';

    const L = root.PadLogic;
    const D = root.PadDom;
    const h = D.h;

    function render(ctx) {
        return h('div', null, [
            h('h1', { text: 'Busy days' }),
            h('p', { class: 'lead spaced', text: 'Stop a day from filling up, and keep time free for lunch or focused work.' }),
            dailyLimit(ctx),
            keepFree(ctx)
        ]);
    }

    function dailyLimit(ctx) {
        const s = ctx.state;
        const limit = s.doc.dailyLimit;
        const on = limit != null;
        const descId = D.newId('d');
        const box = D.checkbox({
            large: true,
            key: 'limit-on',
            checked: on,
            label: 'Close the rest of the day after a set number of meetings',
            onchange: function (e) {
                const checked = e.target.checked;
                ctx.edit(function (d) {
                    if (checked) {
                        d.dailyLimit = s.stashedLimit || L.newDailyLimit();
                    } else {
                        s.stashedLimit = d.dailyLimit;
                        delete d.dailyLimit;
                    }
                }, { render: true, clearErrors: 'dailyLimit' });
            }
        });
        box.querySelector('input').setAttribute('aria-describedby', descId);
        const kind = on ? L.countKind(limit) : 'meetings';
        const countErrorId = D.newId('e');
        return h('section', { class: 'card', 'aria-label': 'Daily limit' }, [
            box,
            h('p', { class: 'card-text indented', id: descId, text: 'Once a day has this many meetings, the rest of the workday shows as Busy, so nobody can book more.' }),
            on ? h('div', { class: 'indented' }, [
                h('div', { class: 'field-row' }, [
                    D.field({
                        label: 'Meetings per day', key: 'limit-max', path: 'dailyLimit.max', inputmode: 'numeric', width: 'number',
                        value: limit.max,
                        oninput: function (e) { ctx.number('dailyLimit.max', e.target.value, function (d, v) { d.dailyLimit.max = v; }); }
                    }),
                    D.field({
                        label: 'Workday starts', key: 'limit-start', path: 'dailyLimit.dayStart', type: 'time', width: 'time',
                        value: limit.dayStart == null ? '08:00' : limit.dayStart,
                        oninput: function (e) { setText(ctx, e.target.value, function (d, v) { d.dailyLimit.dayStart = v; }); }
                    }),
                    D.field({
                        label: 'Workday ends', key: 'limit-end', path: 'dailyLimit.dayEnd', type: 'time', width: 'time',
                        value: limit.dayEnd == null ? '18:00' : limit.dayEnd,
                        oninput: function (e) { setText(ctx, e.target.value, function (d, v) { d.dailyLimit.dayEnd = v; }); }
                    }),
                    D.field({
                        label: 'Block name', key: 'limit-label', path: 'dailyLimit.label', width: 'name',
                        value: limit.label == null ? 'Fully booked' : limit.label,
                        oninput: function (e) { setText(ctx, e.target.value, function (d, v) { d.dailyLimit.label = v; }); }
                    })
                ]),
                h('div', { class: 'field-row' }, [
                    D.selectField({
                        label: 'What counts toward the limit',
                        key: 'limit-count',
                        path: 'dailyLimit.countWhen',
                        errorPaths: 'dailyLimit.countWhen dailyLimit.countWhen.meetings',
                        errorId: countErrorId,
                        value: kind,
                        width: 'match',
                        options: L.COUNT_KINDS,
                        onchange: function (e) {
                            const value = e.target.value;
                            ctx.edit(function (d) { d.dailyLimit = L.withCountKind(d.dailyLimit, value); }, { render: true });
                        }
                    }),
                    kind === 'meetings' ? null : D.field({
                        label: L.textLabel(kind), key: 'limit-count-text', width: 'text',
                        path: 'dailyLimit.countWhen', errorId: countErrorId,
                        value: L.matchText(limit.countWhen),
                        oninput: function (e) {
                            const value = e.target.value;
                            ctx.edit(function (d) { d.dailyLimit.countWhen = L.withMatchText(d.dailyLimit.countWhen, value); });
                        }
                    })
                ])
            ]) : null
        ]);
    }

    function setText(ctx, value, setter) {
        ctx.edit(function (d) { setter(d, value === '' ? null : value); });
    }

    function keepFree(ctx) {
        const s = ctx.state;
        const list = s.doc.keepFree || [];
        const canAdd = L.canAddKeepFree(list);
        const limitId = D.newId('k');
        return h('section', { class: 'card', 'aria-labelledby': 'keep-free-title' }, [
            h('h2', { id: 'keep-free-title', text: 'Time to keep free' }),
            h('p', { class: 'card-text', text: 'A block moves within the window to wherever there is room. Leave out the length to keep the whole window free, for a no-meeting day.' }),
            D.errorSlot('keepFree'),
            h('div', { class: 'stack' }, list.map(function (_, i) { return keepFreeRow(ctx, i); })),
            D.button({
                text: 'Add time to keep free', kind: 'outline spaced-top', key: 'keep-add', disabled: !canAdd,
                describedBy: canAdd ? null : limitId,
                onclick: function () {
                    const index = list.length;
                    s.openKeepFree = index;
                    ctx.edit(function (d) { d.keepFree = L.addKeepFree(d.keepFree); }, { render: true, focus: 'keep-' + index + '-label' });
                }
            }),
            canAdd ? null : h('p', { class: 'hint-text', id: limitId, text: 'You can keep up to ' + L.MAX_KEEP_FREE + ' times free.' })
        ]);
    }

    function keepFreeRow(ctx, i) {
        const s = ctx.state;
        const entry = function () { return s.doc.keepFree[i]; };
        const open = s.openKeepFree === i;
        const title = h('div', { class: 'row-title' });
        const summary = h('div', { class: 'row-sub' });
        ctx.live(function () {
            title.textContent = entry().label || 'Time to keep free';
            summary.textContent = L.keepFreeSummary(entry());
        });
        const days = L.keepFreeDays(entry());
        const path = 'keepFree[' + i + ']';
        const name = entry().label || 'time to keep free ' + (i + 1);
        const daysErrorId = D.newId('e');
        return h('div', { class: 'tinted' }, [
            h('div', { class: 'row tight' }, [
                h('div', { class: 'row-text wide' }, [
                    title,
                    summary,
                    h('div', { class: 'row-problem', 'data-error-prefix': path, hidden: true, text: 'Needs a fix. Open it to see what.' })
                ]),
                h('div', { class: 'days-wrap' }, [
                    h('div', { class: 'days', role: 'group', 'aria-label': 'Days for ' + name, 'aria-describedby': daysErrorId }, L.DAYS.map(function (day, n) {
                        const pressed = L.hasDay(days, day);
                        return h('button', {
                            type: 'button',
                            class: pressed ? 'day on' : 'day',
                            key: 'keep-' + i + '-day-' + day,
                            'aria-pressed': String(pressed),
                            'aria-label': L.DAY_NAMES[n],
                            onclick: function () {
                                ctx.edit(function (d) { d.keepFree[i].days = L.toggleDay(d.keepFree[i].days, day); }, { render: true });
                            }
                        }, day.slice(0, 2));
                    })),
                    D.errorSlot(path + '.days', daysErrorId)
                ]),
                D.button({
                    text: open ? 'Close' : 'Edit',
                    key: 'keep-' + i + '-toggle',
                    expanded: open,
                    ariaLabel: (open ? 'Close ' : 'Edit ') + name,
                    onclick: function () {
                        s.openKeepFree = open ? null : i;
                        ctx.render('keep-' + i + '-toggle');
                    }
                })
            ]),
            open ? keepFreeEditor(ctx, i, path) : null
        ]);
    }

    function keepFreeEditor(ctx, i, path) {
        const s = ctx.state;
        const entry = s.doc.keepFree[i];
        return h('div', { class: 'editor flat' }, [
            h('div', { class: 'field-row' }, [
                D.field({
                    label: 'Name', key: 'keep-' + i + '-label', path: path + '.label', width: 'name', value: entry.label,
                    oninput: function (e) { setText(ctx, e.target.value, function (d, v) { d.keepFree[i].label = v; }); }
                }),
                D.field({
                    label: 'From', key: 'keep-' + i + '-from', path: path + '.from', type: 'time', width: 'time', value: entry.from,
                    oninput: function (e) { setText(ctx, e.target.value, function (d, v) { d.keepFree[i].from = v; }); }
                }),
                D.field({
                    label: 'To', key: 'keep-' + i + '-to', path: path + '.to', type: 'time', width: 'time', value: entry.to,
                    oninput: function (e) { setText(ctx, e.target.value, function (d, v) { d.keepFree[i].to = v; }); }
                })
            ]),
            h('div', { class: 'field-row' }, [
                D.field({
                    label: 'Length in minutes', key: 'keep-' + i + '-minutes', path: path + '.minutes', inputmode: 'numeric', width: 'number',
                    value: entry.minutes, hint: 'Leave blank to keep the whole window free.',
                    oninput: function (e) { ctx.number(path + '.minutes', e.target.value, function (d, v) { d.keepFree[i].minutes = v; }); }
                }),
                D.field({
                    label: 'Best start time', key: 'keep-' + i + '-prefer', path: path + '.prefer', type: 'time', width: 'time', value: entry.prefer,
                    hint: 'Optional. The block goes here when there is room.',
                    oninput: function (e) { setText(ctx, e.target.value, function (d, v) { d.keepFree[i].prefer = v; }); }
                })
            ]),
            h('div', { class: 'editor-actions' }, [
                h('span', { class: 'spacer' }),
                D.button({
                    text: 'Remove', kind: 'danger-link', key: 'keep-' + i + '-remove',
                    onclick: function () {
                        s.openKeepFree = null;
                        ctx.edit(function (d) { d.keepFree = L.removeItem(d.keepFree, i); }, { render: true, clearErrors: 'keepFree', focus: 'keep-add' });
                    }
                }),
                D.button({
                    text: 'Done', kind: 'primary', key: 'keep-' + i + '-done',
                    onclick: function () {
                        s.openKeepFree = null;
                        ctx.render('keep-' + i + '-toggle');
                    }
                })
            ])
        ]);
    }

    root.PadViews = root.PadViews || {};
    root.PadViews.limits = render;
})(window);
