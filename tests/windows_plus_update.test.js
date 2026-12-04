"use strict";
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const test = require("node:test");

const root = path.resolve(__dirname, "..");
const read = file => fs.readFileSync(path.join(root, file), "utf8");

test("Windows one-click update invokes the packaged Plus installer with supported arguments", () => {
  const installer = read("scripts/install-windows.ps1");
  const updater = read("app/windows/src/Pet.Update.cs");
  const parameters = installer.match(/^param\((.+)\)/m)?.[1];
  const argumentsAfterScript = updater.match(/-File \\"\{script\}\\"([^\n]*)/)?.[1];
  assert.ok(parameters && argumentsAfterScript, "installer parameters and update invocation must be present");
  const supported = [...parameters.matchAll(/\]\$(\w+)/g)].map(match => match[1].toLowerCase());
  const supplied = [...argumentsAfterScript.matchAll(/ -(\w+)/g)].map(match => match[1].toLowerCase());
  assert.ok(supplied.includes("update"), "the installer must wait for the running host and restart after updating");
  assert.deepEqual(supplied.filter(name => !supported.includes(name)), [], "the packaged installer must accept every argument");
});
