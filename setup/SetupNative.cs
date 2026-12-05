using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.IO;

public static class SetupNative
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int RowCallback(IntPtr context,int count,IntPtr fields,IntPtr names);

    [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
    private static extern int sqlite3_open_v2(byte[] file,out IntPtr db,int flags,IntPtr vfs);
    [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
    private static extern int sqlite3_busy_timeout(IntPtr db,int milliseconds);
    [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
    private static extern int sqlite3_exec(IntPtr db,byte[] sql,RowCallback callback,IntPtr context,out IntPtr error);
    [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
    private static extern int sqlite3_changes(IntPtr db);
    [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
    private static extern int sqlite3_close(IntPtr db);
    [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
    private static extern void sqlite3_free(IntPtr address);

    public sealed class Row
    {
        public string[] Values { get; set; }
    }

    private static byte[] Bytes(string value)
    {
        return Encoding.UTF8.GetBytes(value+"\0");
    }

    private static string Read(IntPtr pointer)
    {
        if (pointer==IntPtr.Zero) return null;
        int n=0;
        while(Marshal.ReadByte(pointer,n)!=0) n++;
        var bytes=new byte[n];
        Marshal.Copy(pointer,bytes,0,n);
        return Encoding.UTF8.GetString(bytes);
    }

    private static IntPtr Open(string file,int flags)
    {
        IntPtr db;
        int rc=sqlite3_open_v2(Bytes(file),out db,flags,IntPtr.Zero);
        if(rc!=0)
        {
            if(db!=IntPtr.Zero) sqlite3_close(db);
            throw new IOException("Could not open v2rayN database (SQLite "+rc+").");
        }
        sqlite3_busy_timeout(db,5000);
        return db;
    }

    private static void Execute(IntPtr db,string sql,RowCallback callback=null)
    {
        IntPtr error;
        int rc=sqlite3_exec(db,Bytes(sql),callback,IntPtr.Zero,out error);
        string message=Read(error);
        if(error!=IntPtr.Zero) sqlite3_free(error);
        if(rc!=0) throw new IOException("v2rayN database: "+message);
    }

    public static Row[] ReadRows(string path,string query)
    {
        IntPtr db=Open(path,1);
        try
        {
            var rows=new List<Row>();
            Execute(db,query,delegate(IntPtr context,int count,IntPtr fields,IntPtr names) {
                var values=new string[count];
                for(int i=0;i<count;i++) values[i]=Read(Marshal.ReadIntPtr(fields,i*IntPtr.Size));
                rows.Add(new Row {Values=values});
                return 0;
            });
            return rows.ToArray();
        }
        finally { sqlite3_close(db); }
    }

    public static void Apply(string path,string[] updates)
    {
        IntPtr db=Open(path,2);
        try
        {
            Execute(db,"BEGIN IMMEDIATE");
            try
            {
                foreach(string update in updates)
                {
                    Execute(db,update);
                    if(sqlite3_changes(db)!=1) throw new IOException("A v2rayN setting changed before the update.");
                }
                Execute(db,"COMMIT");
            }
            catch { Execute(db,"ROLLBACK"); throw; }
        }
        finally { sqlite3_close(db); }
    }

    public static string BrowserPolicies(string data,bool restore)
    {
        return new BrowserPolicyStore(data).Perform(restore);
    }
}
