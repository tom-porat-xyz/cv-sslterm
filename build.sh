#!/bin/sh
set -e

D=$(readlink -f $(dirname $0))

dotnet publish \
  -r linux-x64 \
  -c Release \
  /p:PublishSingleFile=true \
  -o ${D}/artifacts \
${D}/SslTerm/SslTerm.csproj

