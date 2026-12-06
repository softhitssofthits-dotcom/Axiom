// Независимая область логической отмены. Токен не отменяет IPC или работу хоста.
(function (root, factory) {
  if (typeof module === 'object' && module.exports) module.exports = factory();
  else Object.assign(root, factory());
})(typeof window !== 'undefined' ? window : globalThis, function () {
  class RequestEpoch {
    #current = Object.freeze({ id: 0 });
    get current() { return this.#current; }
    next() {
      this.#current = Object.freeze({ id: this.#current.id + 1 });
      return this.#current;
    }
    isCurrent(token) { return token === this.#current; }
  }
  return { RequestEpoch };
});
