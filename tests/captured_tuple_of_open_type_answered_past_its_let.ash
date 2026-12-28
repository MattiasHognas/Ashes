// expect: k46 k103k46 k2k1036 k101k96 k8#k46 k3k46 k2k36 k1k96 k8#k4!6 k103!k46 k2!k103!6 k101!k96 k8#k46 k2k46 k2k26 k2k96 k8#k46 k3k46 k2k36 k1k96 k8#k46 k2.k46 k2k2.6 k1k96 k8
// A local function answers a tuple around it, and the function around both returns the answer.
let tx (i: Int) = "k" + Ashes.Text.fromInt(i)

let show (st: (Str, List(Str))) =
    match st with
        | (s, js) -> s + Ashes.Text.join(",")(js)

let noise (n: Int) = Ashes.Text.join("")([tx(n), tx(n + 1), tx(n + 2)])

let answered i =
    (let q = (tx(i), [])
    in
        let recursive inner j a =
            if j == 2
            then a
            else
                inner(j + 1)(if j == 0
                then q
                else a)
        in inner(i % 2)((tx(100 + i), [])))

let bound i =
    (let q = (tx(i), [])
    in
        let recursive inner j a =
            if j == 2
            then a
            else
                inner(j + 1)(if j == 0
                then q
                else a)
        in
            let r = inner(0)((tx(100 + i), []))
            in
                let z = noise(i)
                in
                    if Ashes.Text.byteLength(z) == 1
                    then (z, [])
                    else r)

let taken i =
    (let q = (tx(i), [])
    in
        let recursive inner j a =
            if j == 2
            then a
            else
                inner(j + 1)(if j == 0
                then q
                else a)
        in
            match inner(i % 2)((tx(100 + i), [])) with
                | (s, js) -> (s + "!", js))

let paired i =
    (let q = (tx(i), [])
    in
        let recursive inner j a =
            if j == 2
            then a
            else
                inner(j + 1)(if j == 0
                then q
                else a)
        in
            match (inner(0)((tx(1), [])), inner(1)((tx(2), []))) with
                | (a, b) ->
                    if i % 2 == 0
                    then a
                    else b)

let inside i =
    (let q = (tx(i), [])
    in
        let recursive inner j a =
            if j == 2
            then a
            else
                inner(j + 1)(if j == 0
                then q
                else a)
        in
            let f =
                given (u: Unit) -> inner(0)((tx(3), []))
            in f(Unit))

let recursive deeper i =
    (let q = (tx(i), [])
    in
        let recursive inner j a =
            if j == 2
            then a
            else
                inner(j + 1)(if j == 0
                then q
                else a)
        in
            if i <= 1
            then inner(0)((tx(4), []))
            else
                match deeper(i - 1) with
                    | (s, js) -> inner(i % 2)((s + ".", js)))

let pick i =
    (let q = (tx(i), [])
    in
        let choose c =
            if c
            then q
            else (tx(i + 7), [])
        in (choose(i % 2 == 0), choose(i % 3 == 0)))

let recursive go make (i: Int) (st: (Str, List(Str))) (acc: Str) =
    if i == 0
    then acc + show(st)
    else
        let r = make(i)
        in
            let z = noise(i)
            in
                match pick(i) with
                    | (a, b) ->
                        go(make)(i - 1)(if i % 3 == 0
                        then r
                        else
                            if i % 3 == 1
                            then a
                            else b)(acc + show(r) + show(st) + Ashes.Text.fromInt(Ashes.Text.byteLength(z)) + " ")

let rows = [go(answered)(4)(("", []))(""), go(bound)(4)(("", []))(""), go(taken)(4)(("", []))(""), go(paired)(4)(("", []))(""), go(inside)(4)(("", []))(""), go(deeper)(4)(("", []))("")]

rows
|> Ashes.Text.join("#")
|> Ashes.IO.print
