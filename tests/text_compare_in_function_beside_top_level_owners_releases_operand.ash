// A string comparison inside a function releases the substring it compares, even when a
// top-level binding of the enclosing frame owns a slot with the same number.
// expect: 14921a2a3a4a5a6a7a8a9a10a11a12a13a14a15a16a17a18a19a20a
let s1 = Ashes.Text.fromInt(1) + "a"

let s2 = Ashes.Text.fromInt(2) + "a"

let s3 = Ashes.Text.fromInt(3) + "a"

let s4 = Ashes.Text.fromInt(4) + "a"

let s5 = Ashes.Text.fromInt(5) + "a"

let s6 = Ashes.Text.fromInt(6) + "a"

let s7 = Ashes.Text.fromInt(7) + "a"

let s8 = Ashes.Text.fromInt(8) + "a"

let s9 = Ashes.Text.fromInt(9) + "a"

let s10 = Ashes.Text.fromInt(10) + "a"

let s11 = Ashes.Text.fromInt(11) + "a"

let s12 = Ashes.Text.fromInt(12) + "a"

let s13 = Ashes.Text.fromInt(13) + "a"

let s14 = Ashes.Text.fromInt(14) + "a"

let s15 = Ashes.Text.fromInt(15) + "a"

let s16 = Ashes.Text.fromInt(16) + "a"

let s17 = Ashes.Text.fromInt(17) + "a"

let s18 = Ashes.Text.fromInt(18) + "a"

let s19 = Ashes.Text.fromInt(19) + "a"

let s20 = Ashes.Text.fromInt(20) + "a"

let rootOf (name: Str) =
    (let slash = Ashes.Text.indexOf(name)("/")
    in
        if slash < 0
        then name
        else Ashes.Text.substring(name)(0)(slash))

let isWholeName (name: Str) = Ashes.Text.indexOf(name)("/") < 0

let textEndsWith (suffix: Str) (text: Str) =
    Ashes.Text.length(text) >= Ashes.Text.length(suffix) && Ashes.Text.substring(text)(Ashes.Text.length(text) - Ashes.Text.length(suffix))(Ashes.Text.length(suffix)) == suffix

let isElementName (name: Str) = textEndsWith("/e")(name) || textEndsWith("/e!")(name)

let entryRank (name: Str) =
    if isWholeName(name)
    then 2
    else
        if isElementName(name)
        then 0
        else 1

let recursive rounds (n: Int) (count: Int) =
    if n == 0
    then count
    else
        let name = "root" + Ashes.Text.fromInt(n) + "/x"
        in
            rounds(n - 1)(count + entryRank(name) + Ashes.Text.length(rootOf(name)))

Ashes.IO.print(Ashes.Text.fromInt(rounds(200)(0)) + s1 + s2 + s3 + s4 + s5 + s6 + s7 + s8 + s9 + s10 + s11 + s12 + s13 + s14 + s15 + s16 + s17 + s18 + s19 + s20)
