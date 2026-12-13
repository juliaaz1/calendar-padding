// Sends requests to the program and matches each reply to its request by id. Messages the program sends on its own go to listeners by type.
// Every request carries the nonce the program put in the page.
(function (root) {
    'use strict';

    const nonce = root.document.querySelector('meta[name="bridge-nonce"]').getAttribute('content');
    let nextId = 1;
    const pending = new Map();
    const listeners = new Map();

    root.external.receiveMessage(function (text) {
        let message;
        try {
            message = JSON.parse(text);
        } catch (e) {
            return;
        }
        if (!message) {
            return;
        }
        const resolve = pending.get(message.id);
        if (resolve) {
            pending.delete(message.id);
            resolve(message);
            return;
        }
        const listener = message.id == null ? listeners.get(message.type) : null;
        if (listener) {
            listener(message);
        }
    });

    // Resolves with the reply. A reply with ok false carries error text ready to show.
    function request(type, fields) {
        return new Promise(function (resolve) {
            const id = nextId++;
            pending.set(id, resolve);
            root.external.sendMessage(JSON.stringify(Object.assign({}, fields || {}, { id: id, type: type, nonce: nonce })));
        });
    }

    function on(type, listener) {
        listeners.set(type, listener);
    }

    root.PadBridge = { request: request, on: on };
})(window);
