// A helper answers a pair holding a list whose first element is itself a list cell over a list the
// helper owns: `let ts = make(k) in (None, ("b" :: ts) :: [])`, the same over a matched call's
// rest, and in a list literal. The inner cell holds a reference to `ts`, and the outer cell went
// into the arena pair uncopied, so that reference was left to nobody. Each helper is read for 0, 1,
// 2 and 2,000 calls.
// expect: |||81 bs2s1,;|bs2s1,;|b,cs2s1,;|81 bs3s2s1,;bs2s1,;|bs3s2s1,;bs2s1,;|b,cs3s2s1,;b,cs2s1,;|81 46011 7505
let str (n: Int) = "s" + Ashes.Text.fromInt(n)

let recursive make (n: Int) =
    if n <= 0
    then []
    else str(n) :: make(n - 1)

let recursive names (xs: List(Str)) (acc: Str) =
    match xs with
        | [] -> acc
        | x :: rest -> names(rest)(acc + x)

let recursive showL (xss: List(List(Str))) (acc: Str) =
    match xss with
        | [] -> acc
        | xs :: rest -> showL(rest)(acc + names(xs)("") + ",")

let recursive showN (rows: List((Maybe(Int), List(List(Str))))) (acc: Str) =
    match rows with
        | [] -> acc
        | (_, xss) :: rest -> showN(rest)(acc + showL(xss)("") + ";")

let recursive noise (n: Int) (acc: Str) =
    if n <= 0
    then Ashes.Text.length(acc)
    else noise(n - 1)(acc + str(n))

let overLet (n: Int) =
    (let ts = make(n % 3 + 1)
    in (None, ("b" :: ts) :: []))

let overRest (n: Int) =
    match make(n % 3 + 2) with
        | x :: rest -> (None, ("b" :: rest) :: [])
        | [] -> (None, [])

let inLiteral (n: Int) =
    (let ts = make(n % 3 + 1)
    in (None, [["b"], "c" :: ts]))

let recursive callsLet (n: Int) =
    if n <= 0
    then []
    else overLet(n) :: callsLet(n - 1)

let recursive callsRest (n: Int) =
    if n <= 0
    then []
    else overRest(n) :: callsRest(n - 1)

let recursive callsLiteral (n: Int) =
    if n <= 0
    then []
    else inLiteral(n) :: callsLiteral(n - 1)

let once (k: Int) =
    (let a = callsLet(k)
    in
        let b = callsRest(k)
        in
            let c = callsLiteral(k)
            in
                let z = noise(30)("")
                in showN(a)("") + "|" + showN(b)("") + "|" + showN(c)("") + "|" + Ashes.Text.fromInt(z))

let recursive lp (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        lp(i - 1)(acc + Ashes.Text.length(once(i % 7)))

Ashes.IO.print(once(0) + " " + once(1) + " " + once(2) + " " + Ashes.Text.fromInt(2000
|> once
|> Ashes.Text.length) + " " + Ashes.Text.fromInt(lp(100)(0)))
