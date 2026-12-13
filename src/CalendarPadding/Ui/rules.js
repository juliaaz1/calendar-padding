// The Padding rules section.
(function (root) {
    'use strict';

    const L = root.PadLogic;
    const D = root.PadDom;
    const h = D.h;

    function render(ctx) {
        const s = ctx.state;
        const rules = s.doc.rules || [];
        return h('div', null, [
            h('div', { class: 'section-head' }, [
                h('div', { class: 'section-intro' }, [
                    h('h1', { text: 'Padding rules' }),
                    h('p', { class: 'lead', text: 'Each rule adds private Busy blocks before and after matching events, so nobody can book right up against them. Rules are checked from the top, and the first one that matches is used.' })
                ]),
                D.button({ text: 'Add rule', kind: 'outline', key: 'rule-add', onclick: function () { addRule(ctx); } })
            ]),
            D.errorSlot('rules'),
            h('div', { class: 'list' }, rules.map(function (_, i) { return ruleRow(ctx, i, rules.length); })
                .concat([defaultRow(ctx)]))
        ]);
    }

    function addRule(ctx) {
        const rules = (ctx.state.doc.rules || []).concat([L.newRule()]);
        const index = rules.length - 1;
        ctx.state.openRule = index;
        ctx.edit(function (d) { d.rules = rules; }, { render: true, focus: 'rule-' + index + '-kind' });
    }

    function strip(ctx, getBefore, getAfter, getName) {
        const before = h('div', { class: 'hatch strip-before' });
        const after = h('div', { class: 'hatch strip-after' });
        const name = h('div', { class: 'strip-event' });
        ctx.live(function () {
            before.style.width = L.stripWidth(getBefore()) + 'px';
            after.style.width = L.stripWidth(getAfter()) + 'px';
            name.textContent = getName();
        });
        return h('div', { class: 'strip', 'aria-hidden': 'true' }, [before, name, after]);
    }

    function ruleRow(ctx, i, count) {
        const s = ctx.state;
        const rule = function () { return s.doc.rules[i]; };
        const padding = function () { return L.effectivePadding(rule(), s.doc.defaultPadding); };
        const open = s.openRule === i;
        const desc = h('div', { class: 'row-title' });
        const summary = h('div', { class: 'row-sub' });
        const shadowed = h('div', { class: 'row-note', text: 'An earlier rule already matches these events.' });
        ctx.live(function () {
            desc.textContent = L.describeRule(rule());
            summary.textContent = L.ruleSummary(rule(), s.doc.defaultPadding);
            shadowed.hidden = !L.ruleShadowed(s.doc.rules, i);
        });
        const editorId = 'rule-editor-' + i;
        return h('div', { class: 'list-item' }, [
            h('div', { class: 'row' }, [
                h('span', { class: 'rule-num', 'aria-hidden': 'true', text: String(i + 1) }),
                h('div', { class: 'row-text' }, [
                    h('span', { class: 'visually-hidden', text: 'Rule ' + (i + 1) + ': ' }),
                    desc,
                    summary,
                    shadowed,
                    h('div', { class: 'row-problem', 'data-error-prefix': 'rules[' + i + ']', hidden: true, text: 'Needs a fix. Open it to see what.' })
                ]),
                strip(ctx, function () { return padding().before; }, function () { return padding().after; },
                    function () { return L.eventName(rule()); }),
                D.button({
                    text: open ? 'Close' : 'Edit',
                    key: 'rule-' + i + '-toggle',
                    expanded: open,
                    ariaLabel: (open ? 'Close rule ' : 'Edit rule ') + (i + 1),
                    onclick: function () { toggle(ctx, i); }
                })
            ]),
            open ? ruleEditor(ctx, i, count, editorId) : null
        ]);
    }

    function toggle(ctx, i) {
        ctx.state.openRule = ctx.state.openRule === i ? null : i;
        ctx.render('rule-' + i + '-toggle');
    }

    function ruleEditor(ctx, i, count, id) {
        const s = ctx.state;
        const rule = s.doc.rules[i];
        const kind = L.matchKind(rule);
        const padding = L.effectivePadding(rule, s.doc.defaultPadding);
        const defaultLabel = (s.doc.defaultPadding && s.doc.defaultPadding.label) || 'Padding';
        const path = 'rules[' + i + ']';
        const matchErrorId = D.newId('e');
        return h('div', { class: 'editor', id: id }, [
            h('div', { class: 'editor-line' }, [
                D.selectField({
                    label: 'Match',
                    key: 'rule-' + i + '-kind',
                    path: path,
                    errorPaths: path + ' ' + path + '.meetings',
                    errorId: matchErrorId,
                    value: kind,
                    width: 'match',
                    options: L.RULE_KINDS,
                    onchange: function (e) {
                        const value = e.target.value;
                        ctx.edit(function (d) { d.rules[i] = L.withMatchKind(d.rules[i], value); }, { render: true });
                    }
                }),
                kind === 'meetings' ? null : D.field({
                    label: L.textLabel(kind),
                    key: 'rule-' + i + '-text',
                    path: path,
                    errorId: matchErrorId,
                    value: L.matchText(rule),
                    placeholder: 'For example, Gym',
                    width: 'text',
                    oninput: function (e) {
                        const value = e.target.value;
                        ctx.edit(function (d) { d.rules[i] = L.withMatchText(d.rules[i], value); });
                    }
                })
            ]),
            h('div', { class: 'editor-line wide-gap' }, [
                side(ctx, {
                    legend: 'Before the event', when: 'before', key: 'rule-' + i + '-before',
                    minutesPath: path + '.before', labelPath: path + '.labelBefore',
                    minutes: padding.before, label: rule.labelBefore, defaultLabel: defaultLabel,
                    get: function () { return L.effectivePadding(s.doc.rules[i], s.doc.defaultPadding).before; },
                    setMinutes: function (d, v) { d.rules[i].before = v; },
                    setLabel: function (d, v) { d.rules[i].labelBefore = v; }
                }),
                side(ctx, {
                    legend: 'After the event', when: 'after', key: 'rule-' + i + '-after',
                    minutesPath: path + '.after', labelPath: path + '.labelAfter',
                    minutes: padding.after, label: rule.labelAfter, defaultLabel: defaultLabel,
                    get: function () { return L.effectivePadding(s.doc.rules[i], s.doc.defaultPadding).after; },
                    setMinutes: function (d, v) { d.rules[i].after = v; },
                    setLabel: function (d, v) { d.rules[i].labelAfter = v; }
                })
            ]),
            h('div', { class: 'editor-actions' }, [
                D.button({ text: 'Move up', key: 'rule-' + i + '-up', disabled: i === 0, onclick: function () { move(ctx, i, -1); } }),
                D.button({ text: 'Move down', key: 'rule-' + i + '-down', disabled: i === count - 1, onclick: function () { move(ctx, i, 1); } }),
                h('span', { class: 'spacer' }),
                D.button({ text: 'Remove rule', kind: 'danger-link', key: 'rule-' + i + '-remove', onclick: function () { remove(ctx, i); } }),
                D.button({ text: 'Done', kind: 'primary', key: 'rule-' + i + '-done', onclick: function () { toggle(ctx, i); } })
            ])
        ]);
    }

    // Moves the rule and keeps focus on the same button, or on the other one when the rule reaches the end.
    function move(ctx, i, offset) {
        const target = i + offset;
        const last = ctx.state.doc.rules.length - 1;
        const atEnd = offset < 0 ? target === 0 : target === last;
        const pressed = offset < 0 ? 'up' : 'down';
        const other = offset < 0 ? 'down' : 'up';
        ctx.state.openRule = target;
        ctx.edit(function (d) { d.rules = L.moveItem(d.rules, i, offset); }, {
            render: true,
            clearErrors: 'rules',
            focus: 'rule-' + target + '-' + (atEnd ? other : pressed)
        });
    }

    function remove(ctx, i) {
        ctx.state.openRule = null;
        ctx.edit(function (d) { d.rules = L.removeItem(d.rules, i); }, { render: true, clearErrors: 'rules', focus: 'rule-add' });
        ctx.setNotice('Rule ' + (i + 1) + ' removed.');
    }

    // The minutes stepper and block name for one side of the event.
    function side(ctx, o) {
        const minutesId = D.newId('m');
        const errorId = minutesId + '-error';
        const input = h('input', {
            id: minutesId,
            class: 'stepper-input',
            type: 'text',
            inputmode: 'numeric',
            key: o.key + '-minutes',
            'data-path': o.minutesPath,
            value: String(o.minutes),
            'aria-describedby': errorId,
            oninput: function (e) {
                ctx.number(o.minutesPath, e.target.value, function (d, v) { o.setMinutes(d, v); });
            },
            onchange: function () {
                ctx.clearLocalError(o.minutesPath);
                input.value = String(o.get());
            }
        });
        function step(direction) {
            if (!ctx.hasLocalError(o.minutesPath)) {
                const value = L.stepMinutes(o.get(), direction);
                input.value = String(value);
                ctx.number(o.minutesPath, String(value), function (d, v) { o.setMinutes(d, v); });
            }
        }
        const more = o.when === 'before' ? 'More time before' : 'More time after';
        const less = o.when === 'before' ? 'Less time before' : 'Less time after';
        const legendId = D.newId('l');
        return h('fieldset', { class: 'side', 'aria-labelledby': legendId }, [
            h('legend', { class: 'field-label', id: legendId, text: o.legend }),
            h('div', { class: 'side-line' }, [
                h('div', { class: 'field' }, [
                    h('label', { class: 'visually-hidden', for: minutesId, text: 'Minutes ' + o.when }),
                    h('div', { class: 'stepper' }, [
                        h('button', { type: 'button', class: 'step', key: o.key + '-less', 'aria-label': less, onclick: function () { step(-1); } }, '−'),
                        input,
                        h('span', { class: 'stepper-unit', 'aria-hidden': 'true', text: 'min' }),
                        h('button', { type: 'button', class: 'step', key: o.key + '-more', 'aria-label': more, onclick: function () { step(1); } }, '+')
                    ]),
                    D.errorSlot(o.minutesPath, errorId)
                ]),
                o.labelPath == null ? null : D.field({
                    label: 'Block name',
                    plain: true,
                    key: o.key + '-label',
                    path: o.labelPath,
                    value: o.label || o.defaultLabel,
                    width: 'label',
                    oninput: function (e) {
                        const value = e.target.value;
                        ctx.edit(function (d) { o.setLabel(d, value.trim() === '' ? null : value); });
                    }
                })
            ])
        ]);
    }

    // "Everything else": the padding for events no rule matches.
    function defaultRow(ctx) {
        const s = ctx.state;
        const open = s.openRule === 'default';
        const defaults = function () { return s.doc.defaultPadding || {}; };
        const summary = h('div', { class: 'row-sub' });
        const before = h('div', { class: 'hatch strip-before' });
        const after = h('div', { class: 'hatch strip-after' });
        ctx.live(function () {
            summary.textContent = L.defaultSummary(defaults());
            before.style.width = L.stripWidth(defaults().before) + 'px';
            after.style.width = L.stripWidth(defaults().after) + 'px';
        });
        const ensure = function (d) {
            d.defaultPadding = d.defaultPadding || {};
            return d.defaultPadding;
        };
        return h('div', { class: 'list-item last' }, [
            h('div', { class: 'row everything-else' }, [
                h('span', { class: 'rule-num blank', 'aria-hidden': 'true' }),
                h('div', { class: 'row-text' }, [
                    h('div', { class: 'row-title', text: 'Everything else' }),
                    summary,
                    h('div', { class: 'row-problem', 'data-error-prefix': 'defaultPadding', hidden: true, text: 'Needs a fix. Open it to see what.' })
                ]),
                h('div', { class: 'strip', 'aria-hidden': 'true' }, [before, h('div', { class: 'strip-event dashed', text: 'Event' }), after]),
                D.button({
                    text: open ? 'Close' : 'Edit',
                    key: 'default-toggle',
                    expanded: open,
                    ariaLabel: open ? 'Close everything else' : 'Edit everything else',
                    onclick: function () {
                        s.openRule = open ? null : 'default';
                        ctx.render('default-toggle');
                    }
                })
            ]),
            open ? h('div', { class: 'editor' }, [
                h('p', { class: 'hint-text', text: 'Padding for events that no rule matches. Leave both at 0 for no padding.' }),
                h('div', { class: 'editor-line wide-gap' }, [
                    side(ctx, {
                        legend: 'Before the event', when: 'before', key: 'default-before',
                        minutesPath: 'defaultPadding.before', labelPath: null,
                        minutes: L.effectivePadding({}, defaults()).before,
                        get: function () { return L.effectivePadding({}, defaults()).before; },
                        setMinutes: function (d, v) { ensure(d).before = v; }
                    }),
                    side(ctx, {
                        legend: 'After the event', when: 'after', key: 'default-after',
                        minutesPath: 'defaultPadding.after', labelPath: null,
                        minutes: L.effectivePadding({}, defaults()).after,
                        get: function () { return L.effectivePadding({}, defaults()).after; },
                        setMinutes: function (d, v) { ensure(d).after = v; }
                    }),
                    D.field({
                        label: 'Block name',
                        key: 'default-label',
                        path: 'defaultPadding.label',
                        value: defaults().label == null ? 'Padding' : defaults().label,
                        width: 'label',
                        hint: 'Also used by rules that leave their block names blank.',
                        oninput: function (e) {
                            const value = e.target.value;
                            ctx.edit(function (d) { ensure(d).label = value.trim() === '' ? null : value; });
                        }
                    })
                ]),
                h('div', { class: 'editor-actions' }, [
                    h('span', { class: 'spacer' }),
                    D.button({
                        text: 'Done', kind: 'primary', key: 'default-done',
                        onclick: function () {
                            s.openRule = null;
                            ctx.render('default-toggle');
                        }
                    })
                ])
            ]) : null
        ]);
    }

    root.PadViews = root.PadViews || {};
    root.PadViews.rules = render;
})(window);
