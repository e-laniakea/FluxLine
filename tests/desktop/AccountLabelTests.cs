using System;

namespace FluxLine {
    internal static class AccountLabelTests {
        static void Expect(string actual,string expected=""){
            if(actual!=expected)throw new Exception("Google display name validation failed");
        }
        internal static void Run(){
            Expect(AccountLabel.FromButton("Google Account: First Last (test@example.invalid)"),"First Last");
            Expect(AccountLabel.FromButton("Google 帐号： 张  三（test@example.invalid）"),"张 三");
            Expect(AccountLabel.FromButton("Google 账号\n林小雨\nsample@example.invalid"),"林小雨");
            Expect(AccountLabel.FromButton("Google 帳戶：\r\n山田 太郎\r\n(test@example.invalid)"),"山田 太郎");
            Expect(AccountLabel.FromButton("Google Account: 김민수"),"김민수");
            Expect(AccountLabel.FromButton("Google Account: First Last (test@example.invalid), Google Account"),"First Last");
            Expect(AccountLabel.FromButton("Google 帐号：林 小雨（test@example.invalid），账号菜单"),"林 小雨");
            Expect(AccountLabel.FromButton("Google Account: (test@example.invalid), Google Account"));
            Expect(AccountLabel.FromButton("Google Account: Anne-Marie J. O’Neill"),"Anne-Marie J. O’Neill");
            foreach(var label in new[]{null,"Google Account","Google Account: demo@example.invalid",
                "Google 帳號：（test@example.invalid）","Google Account: Sign in","Profile: Example",
                "Google Account: First\nSecond","Google Account: Password sample","Invalid Google Account: First"})
                Expect(AccountLabel.FromButton(label));
            foreach(var value in new[]{null,"","test@example.invalid","Foo (test@example.invalid)",
                "https://example.invalid","www.example.invalid","Google 账号","Guest","Test\u202eName",
                "Test\nName","X123456","Token sample",new string('a',90)})Expect(AccountLabel.Clean(value));
            Console.WriteLine("OK  account label extraction and cache validation");
        }
    }
}
