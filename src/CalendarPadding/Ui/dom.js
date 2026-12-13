// Small helpers that build page elements, form fields and the question dialog.
(function (root) {
    'use strict';

    const doc = root.document;
    let uniqueId = 0;

    // h('button', { class: 'btn', onclick: fn }, 'Save') builds an element. Props starting with "on" add listeners.
    function h(tag, props, children) {
        const el = tag === 'svg' || tag === 'path' || tag === 'rect'
            ? doc.createElementNS('http://www.w3.org/2000/svg', tag)
            : doc.createElement(tag);
        const p = props || {};
        Object.keys(p).forEach(function (name) {
            const value = p[name];
            if (value == null || value === false) {
                return;
            }
            if (name.indexOf('on') === 0 && typeof value === 'function') {
                el.addEventListener(name.slice(2), value);
            } else if (name === 'class') {
                el.setAttribute('class', value);
            } else if (name === 'text') {
                el.textContent = value;
            } else if (name === 'key') {
                el.setAttribute('data-key', value);
            } else if (name === 'value' || name === 'checked' || name === 'disabled' || name === 'hidden') {
                el[name] = value;
                if (name !== 'value' && name !== 'checked') {
                    el.setAttribute(name, '');
                }
            } else {
                el.setAttribute(name, value === true ? '' : String(value));
            }
        });
        append(el, children);
        return el;
    }

    function append(el, children) {
        if (children == null || children === false) {
            return;
        }
        if (Array.isArray(children)) {
            children.forEach(function (c) { append(el, c); });
            return;
        }
        el.appendChild(typeof children === 'string' || typeof children === 'number'
            ? doc.createTextNode(String(children))
            : children);
    }

    function newId(prefix) {
        uniqueId += 1;
        return prefix + '-' + uniqueId;
    }

    // The place a field's error is shown. paths is one path or several separated by spaces.
    function errorSlot(paths, id) {
        return h('span', { class: 'field-error', 'data-error-for': paths, id: id, hidden: true });
    }

    // A labelled input with an optional hint, environment note and its error slot.
    // o: { label, key, path, errorPaths, errorId, value, type, width, placeholder, hint, note, oninput, onchange, min, max, inputmode, autocomplete, plain }
    // With errorId, the input is described by that existing error slot and gets none of its own.
    function field(o) {
        const inputId = newId('f');
        const hintId = o.hint ? inputId + '-hint' : null;
        const noteId = o.note ? inputId + '-note' : null;
        const errorId = o.errorId || inputId + '-error';
        const input = h('input', {
            id: inputId,
            type: o.type || 'text',
            class: 'input' + (o.width ? ' w-' + o.width : ''),
            key: o.key,
            'data-path': o.path,
            value: o.value == null ? '' : String(o.value),
            placeholder: o.placeholder,
            min: o.min,
            max: o.max,
            step: o.step,
            inputmode: o.inputmode,
            autocomplete: o.autocomplete || 'off',
            spellcheck: 'false',
            'aria-describedby': [hintId, noteId, errorId].filter(Boolean).join(' '),
            oninput: o.oninput,
            onchange: o.onchange
        });
        return h('div', { class: 'field' }, [
            h('label', { class: o.plain ? 'field-label plain' : 'field-label', for: inputId, text: o.label }),
            input,
            o.hint ? h('span', { class: 'hint', id: hintId, text: o.hint }) : null,
            environmentNote(o.note, noteId),
            o.errorId ? null : errorSlot(o.errorPaths || o.path || '', errorId)
        ]);
    }

    // The note that an environment variable sets a field's value. note: { text, value }, value may be null.
    function environmentNote(note, id) {
        if (!note) {
            return null;
        }
        return h('div', { class: 'env-note', id: id || undefined }, [
            h('span', { text: note.text }),
            note.value ? h('span', { class: 'env-value', text: note.value }) : null
        ]);
    }

    // A labelled select. options: [{ value, label }]. errorId, when given, is the id of its error slot.
    function selectField(o) {
        const selectId = newId('s');
        const errorId = o.errorId || selectId + '-error';
        const select = h('select', {
            id: selectId,
            class: 'input select' + (o.width ? ' w-' + o.width : ''),
            key: o.key,
            'data-path': o.path,
            'aria-describedby': errorId,
            onchange: o.onchange
        }, o.options.map(function (opt) {
            return h('option', { value: opt.value, text: opt.label });
        }));
        select.value = o.value;
        return h('div', { class: 'field' }, [
            h('label', { class: 'field-label', for: selectId, text: o.label }),
            select,
            errorSlot(o.errorPaths || o.path || '', errorId)
        ]);
    }

    function checkbox(o) {
        const id = newId('c');
        return h('label', { class: o.large ? 'check large' : 'check', for: id }, [
            h('input', { id: id, type: 'checkbox', key: o.key, checked: !!o.checked, onchange: o.onchange }),
            h('span', { text: o.label })
        ]);
    }

    function button(o) {
        return h('button', {
            type: 'button',
            class: 'btn ' + (o.kind || 'secondary'),
            key: o.key,
            disabled: !!o.disabled,
            'aria-label': o.ariaLabel,
            'aria-expanded': o.expanded == null ? null : String(o.expanded),
            'aria-pressed': o.pressed == null ? null : String(o.pressed),
            'aria-describedby': o.describedBy,
            onclick: o.onclick
        }, o.text);
    }

    const TEXT_TYPES = ['text', 'search', 'password', 'email'];

    function isTextInput(el) {
        return !!el && el.tagName === 'INPUT' && TEXT_TYPES.indexOf(el.type) >= 0;
    }

    // Keeps keyboard focus on the element with the same data-key after the page is rebuilt.
    // A text box that keeps focus also keeps what was typed in it, and the caret where the box has one (an email box has none).
    function keepFocus(rebuild, fallbackKey) {
        const active = doc.activeElement;
        const key = active && active.getAttribute ? active.getAttribute('data-key') : null;
        const typing = isTextInput(active) ? { value: active.value, start: active.selectionStart, end: active.selectionEnd } : null;
        const scroller = doc.getElementById('content');
        const top = scroller ? scroller.scrollTop : 0;
        rebuild();
        if (scroller) {
            scroller.scrollTop = top;
        }
        const target = fallbackKey || key;
        focusKey(target);
        const now = doc.activeElement;
        if (typing && target === key && isTextInput(now) && now.getAttribute('data-key') === key) {
            now.value = typing.value;
            if (typing.start != null) {
                now.setSelectionRange(typing.start, typing.end);
            }
        }
    }

    function focusKey(key) {
        if (!key) {
            return;
        }
        const el = doc.querySelector('[data-key="' + cssEscape(key) + '"]');
        if (el && !el.disabled) {
            el.focus({ preventScroll: false });
        }
    }

    function cssEscape(text) {
        return String(text).replace(/["\\]/g, '\\$&');
    }

    let dismiss = null;

    // Asks a question in the window and resolves with the value of the button chosen, or cancelValue on Escape.
    // o: { title, text, buttons: [{ text, value, kind }], focus, cancelValue }
    function choose(o) {
        const dialog = doc.getElementById('dialog');
        const buttons = doc.getElementById('dialog-buttons');
        const returnFocus = doc.activeElement;
        doc.getElementById('dialog-title').textContent = o.title;
        doc.getElementById('dialog-text').textContent = o.text || '';
        doc.getElementById('dialog-text').hidden = !o.text;
        buttons.textContent = '';
        return new Promise(function (resolve) {
            function finish(result) {
                dialog.removeEventListener('cancel', onCancel);
                dismiss = null;
                if (dialog.open) {
                    dialog.close();
                }
                if (returnFocus && returnFocus.isConnected) {
                    returnFocus.focus();
                }
                resolve(result);
            }
            function onCancel(e) {
                e.preventDefault();
                finish(o.cancelValue);
            }
            dialog.addEventListener('cancel', onCancel);
            dismiss = function () { finish(o.cancelValue); };
            let focus = null;
            o.buttons.forEach(function (b) {
                const el = h('button', { type: 'button', class: 'btn ' + (b.kind || 'secondary'), onclick: function () { finish(b.value); } }, b.text);
                buttons.appendChild(el);
                if (b.value === o.focus) {
                    focus = el;
                }
            });
            dialog.showModal();
            (focus || buttons.lastChild).focus();
        });
    }

    // Asks a question with Cancel and one confirm button. Resolves with true when confirm is chosen.
    // o: { title, text, confirm, cancel, danger }
    function ask(o) {
        return choose({
            title: o.title,
            text: o.text,
            buttons: [
                { text: o.cancel || 'Cancel', value: false },
                { text: o.confirm, value: true, kind: o.danger ? 'danger-solid' : 'primary' }
            ],
            focus: !o.danger,
            cancelValue: false
        });
    }

    // Closes an open question as if Escape was pressed.
    function dismissDialog() {
        if (dismiss) {
            dismiss();
        }
    }

    function dialogOpen() {
        return doc.getElementById('dialog').open;
    }

    root.PadDom = {
        h: h,
        append: append,
        newId: newId,
        errorSlot: errorSlot,
        field: field,
        environmentNote: environmentNote,
        selectField: selectField,
        checkbox: checkbox,
        button: button,
        keepFocus: keepFocus,
        focusKey: focusKey,
        isTextInput: isTextInput,
        choose: choose,
        ask: ask,
        dismissDialog: dismissDialog,
        dialogOpen: dialogOpen
    };
})(window);
