export function show(dialog) {
    dialog.querySelector("form").reset();
    dialog.showModal();
}

export function close(dialog) {
    dialog.close();
}
