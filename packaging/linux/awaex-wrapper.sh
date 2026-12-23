#!/bin/sh
export LD_LIBRARY_PATH="/usr/lib/awaex${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
exec /usr/lib/awaex/awaex.Desktop "$@"
