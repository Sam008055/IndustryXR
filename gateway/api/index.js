"use strict";

const { makeRequestHandler } = require("../server.js");

let cachedHandler = null;

module.exports = (req, res) => {
  if (!cachedHandler) {
    cachedHandler = makeRequestHandler();
  }
  return cachedHandler(req, res);
};
