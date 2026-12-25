This file is intentionally NOT valid C#.

It exists so that compile-exclusion is observable: Oracle.Core.csproj removes
excluded/** from compilation via <Compile Remove="excluded/**" />, and the
equivalent instruction must survive the Pbx round trip
(prebuild.xml <Files>/<Match> exclusion -> generated Compile Remove).

If any build of this project ever succeeds while this file is being compiled,
the exclusion has been lost and the round trip is broken.

{{{ this is not valid C# and must never be compiled {{{
