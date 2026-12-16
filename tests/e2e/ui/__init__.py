# Copyright (c) 2021
# SPDX-License-Identifier: MIT
"""Browser tests of the Essentials page in Quasar: Playwright and axe, headless.

The tests open the page of the test identity (``/essentials-test``) in a
headless Chromium inside the runner container and use it the way an
administrator does: tabs, config editor, profiles, homes, commands. Nothing
here touches a desktop, starts a game client or acts as a connected player.
See tests/docker/README.md.
"""
