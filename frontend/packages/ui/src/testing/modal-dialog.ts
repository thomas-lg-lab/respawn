/**
 * jsdom has the `<dialog>` element but none of its methods. What the specs need of them: the
 * `open` attribute, and the `close` event. The backdrop and the hold on the focus are the
 * browser's, and only seen there.
 */
HTMLDialogElement.prototype.showModal = function (this: HTMLDialogElement) {
  this.open = true;
};
HTMLDialogElement.prototype.close = function (this: HTMLDialogElement) {
  if (!this.open) return;
  this.open = false;
  this.dispatchEvent(new Event('close'));
};
