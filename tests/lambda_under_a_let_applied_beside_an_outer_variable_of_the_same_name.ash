// expect: k2/k1!|k15 k3YY?|k1!k2k1:9 k4|k4k9 k6k7k5.k5. k8.k1,k1 k1k2k1
type Rec =
    | name: Str
    | num: Int

let tx (i: Int) = "k" + Ashes.Text.fromInt(i)

let go (i: Int) =
    (let s = tx(1)
    in
        let r =
            ((let s = tx(2)
            in
                given (u: Str) -> s + "/" + u))(s + "!")
        in r + "|" + s + Ashes.Text.fromInt(i))

let two (y: Str) =
    ((let y = tx(3)
    in
        given (u: Str) ->
            given (v: Str) -> y + u + v))(y)(y + "?")

let twice (s: Str) =
    ((let s = s + "!"
    in
        let s = s + tx(2)
        in
            given (u: Str) -> s + u))(s)

let field (r: Rec) =
    ((let r = Rec(name = tx(4), num = 1)
    in
        given (u: Str) ->
            match Some(r.name) with
                | Some(r) -> r + "|" + u
                | None -> r.name))(r.name + tx(r.num))

let inner (s: Str) =
    ((let s = tx(6)
    in
        given (u: Str) ->
            let f =
                given (s: Str) -> s + u
            in
                let s =
                    s + f(tx(7))
                in s + u))(s + ".")

let recursion (go: Str) =
    ((let go = tx(8)
    in
        given (u: Str) ->
            let recursive walk n =
                if n == 0
                then go + "."
                else walk(n - 1)
            in
                let recursive go n =
                    if n == 0
                    then u
                    else u + "," + go(n - 1)
                in walk(3) + go(1)))(go + "")

let named (s: Str) =
    ((let s = tx(2)
    in
        let g =
            given (u: Str) -> u + s
        in g))(s) + s

Ashes.IO.print(go(5) + " " + two("Y") + "|" + twice("k1") + ":9 " + field(Rec(name = "k4", num = 9)) + " " + inner("k5") + " " + recursion("k1") + " " + named("k1"))
