// expect: cd0nab0mef0oij0pgh0,gh0 cd1nab1mef1oij1qgh1,gh1kl0r cd3nab3mef3oij3qgh3,gh3kl0rkl1rkl2r 6200
let id (text: Str) = text + ""

let keep x = x

let choose x y n =
    if n % 2 == 0
    then x
    else y

let showView (v: Bytes) =
    v
    |> Ashes.Byte.length
    |> Ashes.Byte.subText(v)(0)

let ofLet (n: Int) =
    (let s = id("ab" + Ashes.Text.fromInt(n))
    in
        let w = Ashes.Byte.fromText(s)
        in keep((w, "m")))

let ofText (n: Int) =
    (let s = id("cd" + Ashes.Text.fromInt(n))
    in
        let w = s
        in keep((w, "n")))

let ofCall (n: Int) =
    (let s = id("ef" + Ashes.Text.fromInt(n))
    in keep((Ashes.Byte.fromText(s), "o")))

let inList (n: Int) =
    (let s = id("gh" + Ashes.Text.fromInt(n))
    in
        let w = Ashes.Byte.fromText(s)
        in keep([w, w]))

let either (n: Int) =
    (let s = id("ij" + Ashes.Text.fromInt(n))
    in
        let w = Ashes.Byte.fromText(s)
        in choose((w, "p"))((w, "q"))(n))

let recursive collect i n acc =
    if i == n
    then acc
    else
        let s = id("kl" + Ashes.Text.fromInt(i))
        in
            let w = Ashes.Byte.fromText(s)
            in
                match keep((w, "r")) with
                    | (b, m) -> collect(i + 1)(n)(acc + showView(b) + m)

let shown pair =
    match pair with
        | (w, m) -> showView(w) + m

let walk n =
    (match ofText(n) with
        | (t, m) -> t + m) + shown(ofLet(n)) + shown(ofCall(n)) + shown(either(n)) + Ashes.Text.join(",")(n
    |> inList
    |> Ashes.Collection.List.map(showView)) + collect(0)(n)("")

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(walk(i % 5)))

Ashes.IO.print(walk(0) + " " + walk(1) + " " + walk(3) + " " + Ashes.Text.fromInt(rounds(0)(0)))
