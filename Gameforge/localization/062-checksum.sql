SET NOCOUNT ON;
DECLARE @s nvarchar(max)=N'';
SELECT @s+=N'SELECT '''+t.name+N''' t,COUNT(*) n,CHECKSUM_AGG(CHECKSUM('+cols.c+N')) h FROM '+QUOTENAME(SCHEMA_NAME(t.schema_id))+N'.'+QUOTENAME(t.name)+N' UNION ALL '
FROM sys.tables t CROSS APPLY (SELECT STUFF((SELECT N','+QUOTENAME(c.name) FROM sys.columns c JOIN sys.types ty ON ty.user_type_id=c.user_type_id WHERE c.object_id=t.object_id AND ty.name NOT IN ('xml','text','ntext','image','timestamp','geography','geometry','sql_variant','hierarchyid') AND NOT (t.name='TITEMCHART' AND c.name='szNAME') AND NOT (t.name='TNPCCHART' AND c.name IN ('szName','NC_szName2')) AND NOT (t.name='TMONSTERCHART' AND c.name IN ('szName','szName2')) AND NOT (t.name='TWelcomeMailSettings' AND c.name IN ('Title','Message')) ORDER BY c.column_id FOR XML PATH('')),1,1,N'')) cols(c) WHERE cols.c IS NOT NULL;
SET @s=LEFT(@s,LEN(@s)-10);
EXEC(@s+N' ORDER BY 1');
