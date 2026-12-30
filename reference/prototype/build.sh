cd /home/claude/theseus && mcs -langversion:7 -sdk:4.8 -r:System.Web.Extensions -r:System.IO.Compression -r:System.IO.Compression.FileSystem -out:bin/core.exe core/*.cs 2>&1 | grep -E 'error' | head
