#!/bin/sh
set -e

D=$(readlink -f $(dirname $0))
P=${D}/SslTerm/SslTerm.csproj

# generate help by running the 'help' command,
# build it before so all warnings will be shown on the screen, and not as part of `dotnet run`.
# ('--verbosity quiet' to `dotnet run` will no silence build warnings)
dotnet build ${P}
dotnet run --no-build -v quiet -p ${P} -- help > ${D}/docs/generated-help.txt

# concat all docs files into a single file.
cat ${D}/docs/readme.md ${D}/docs/generated-help.txt > ${D}/README.md

