#!/bin/sh
set -eu
cd "$(dirname "$0")/.."
mkdir -p work/antigravity-quota
swiftc app/mac/AntigravityActivity.swift tests/antigravity_activity.swift -o work/antigravity-quota/activity-tests
work/antigravity-quota/activity-tests
