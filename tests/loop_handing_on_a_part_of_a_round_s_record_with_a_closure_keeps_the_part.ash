// expect: word22word26.,word33word39.;word11word13.,word11word13.;word11word13.,word11word13.;word11,word11;word8,word8;word22word26.,word33word39.;word21,word31;word13.,word13.;word1word11word13.,word1word11word13.;word111.,word111.;word1211,word1211;word11,word11;word61.,word61.;word1word13.,word1word13.;word1.,word1.;word11word13.word12word1,word11word13.word12word1;
// A loop binds a record holding a closure on every round and hands a field of it, or a part matched out of
// one, to the next round or answers it: the record goes at the round's end, the part stays.
type In =
    | a: Str
    | b: List(Str)

type Deep =
    | run: Int -> Str
    | dtags: List(Str)

type Cup =
    | Cup(Str)
    | Empty

type Box =
    | Box(Int -> Str, List(Str), Str)

type Rec =
    | go: Int -> Str
    | tags: List(Str)
    | name: Str

type RInts =
    | igo: Int -> Str
    | ints: List(Int)

type RIn =
    | ngo: Int -> Str
    | inner: In

type RCup =
    | cgo: Int -> Str
    | cup: Cup

type RPair =
    | pgo: Int -> Str
    | pair: (Str, List(Str))

type RPairs =
    | qgo: Int -> Str
    | pairs: List((Str, Str))

type ROpt =
    | ogo: Int -> Str
    | opt: Maybe(Str)

type RDeep =
    | dgo: Int -> Str
    | deep: Deep

type RGos =
    | gos: List(Int -> Str)
    | gname: Str

let tx (i: Int) = "word" + Ashes.Text.fromInt(i)

let mk (i: Int) =
    (let t = tx(i)
    in
        given (x: Int) -> t + Ashes.Text.fromInt(x))

let recursive joined xs =
    match xs with
        | [] -> "."
        | x :: rest -> x + joined(rest)

let recursive sum (xs: List(Int)) =
    match xs with
        | [] -> 0
        | x :: rest -> x + sum(rest)

let rec (i: Int) = Rec(go = mk(i), tags = [tx(i * 11), tx(i * 13)], name = tx(i + 7))

let rints (i: Int) = RInts(igo = mk(i), ints = [i, i + 1])

let rin (i: Int) = RIn(ngo = mk(i), inner = In(a = tx(i + 20), b = [tx(i + 30)]))

let rcup (i: Int) =
    RCup(cgo = mk(i), cup = i + 40
    |> tx
    |> Cup)

let rpair (i: Int) = RPair(pgo = mk(i), pair = (tx(i + 50), [tx(i + 60)]))

let rpairs (i: Int) = RPairs(qgo = mk(i), pairs = [(tx(i + 70), tx(i + 80))])

let ropt (i: Int) =
    ROpt(ogo = mk(i), opt = i + 90
    |> tx
    |> Some)

let rdeep (i: Int) = RDeep(dgo = mk(i), deep = Deep(run = mk(i + 100), dtags = [tx(i + 110)]))

let rgos (i: Int) = RGos(gos = [mk(i + 120), mk(i + 130)], gname = tx(i + 3))

let box (i: Int) =
    i + 7
    |> tx
    |> Box(mk(i))([tx(i * 11), tx(i * 13)])

let recursive all (xs: List(Int -> Str)) =
    match xs with
        | [] -> "."
        | x :: rest -> x(1) + all(rest)

let same x = x

let keepTail (xs: List(Str)) =
    match xs with
        | _ :: rest -> rest
        | [] -> []

let k59 (i: Int) =
    (let r = rec(i)
    in
        let recursive lp n t =
            if n == 0
            then t
            else lp(n - 1)(r.tags)
        in lp(i)([]))

let u59 (i: Int) =
    i
    |> k59
    |> joined

let k60 (i: Int) =
    (let recursive lp n st =
        if n == 0
        then st
        else
            let r = rec(n)
            in lp(n - 1)(r.tags)
    in lp(i)([]))

let u60 (i: Int) =
    i
    |> k60
    |> joined

let k61 (i: Int) =
    (let recursive lp n st =
        if n == 0
        then st
        else
            lp(n - 1)(let r = rec(n)
            in r.tags)
    in lp(i)([]))

let u61 (i: Int) =
    i
    |> k61
    |> joined

let k62 (i: Int) =
    (let recursive lp n st =
        if n == 0
        then st
        else
            let r = rec(n)
            in lp(n - 1)(r.go)
    in
        1
        |> mk
        |> lp(i))

let u62 (i: Int) = k62(i)(1)

let k63 (i: Int) =
    (let recursive lp n st =
        if n == 0
        then st
        else
            let r = rec(n)
            in lp(n - 1)(r.name)
    in lp(i)(""))

let u63 (i: Int) = k63(i)

let k64 (i: Int) =
    (let recursive lp n st =
        if n == 0
        then
            let r = rec(i)
            in r.tags
        else lp(n - 1)(tx(n) :: st)
    in lp(i)([]))

let u64 (i: Int) =
    i
    |> k64
    |> joined

let k65 (i: Int) =
    (let recursive lp n st =
        if n == 0
        then
            let r = rec(i)
            in r.go
        else
            n
            |> mk
            |> lp(n - 1)
    in
        3
        |> mk
        |> lp(i))

let u65 (i: Int) = k65(i)(1)

let k66 (i: Int) =
    (let recursive lp n st =
        if n == 0
        then st
        else
            let r = rec(n)
            in
                match r.tags with
                    | _ :: t -> lp(n - 1)(t)
                    | [] -> lp(n - 1)(st)
    in lp(i)([]))

let u66 (i: Int) =
    i
    |> k66
    |> joined

let k67 (i: Int) =
    (let recursive lp n st =
        if n == 0
        then st
        else
            let r = rec(n)
            in lp(n - 1)(tx(n) :: r.tags)
    in lp(i)([]))

let u67 (i: Int) =
    i
    |> k67
    |> joined

let k75 (i: Int) =
    (let recursive lp n st =
        if n == 0
        then st
        else
            let r = rdeep(n)
            in
                let q = r.deep
                in lp(n - 1)(q.dtags)
    in lp(i)([]))

let u75 (i: Int) =
    i
    |> k75
    |> joined

let k76 (i: Int) =
    (let recursive lp n st =
        if n == 0
        then st
        else
            let r = rgos(n)
            in
                match r.gos with
                    | g :: _ -> lp(n - 1)(g)
                    | [] -> lp(n - 1)(st)
    in
        1
        |> mk
        |> lp(i))

let u76 (i: Int) = k76(i)(1)

let k77 (i: Int) =
    (let recursive lp n st =
        if n == 0
        then st
        else
            let r = rec(n)
            in
                match r.tags with
                    | x :: _ -> lp(n - 1)(x)
                    | [] -> lp(n - 1)(st)
    in lp(i)(""))

let u77 (i: Int) = k77(i)

let k78 (i: Int) =
    (let recursive lp n st =
        if n == 0
        then st
        else
            let r = rpair(n)
            in
                match r.pair with
                    | (_, t) -> lp(n - 1)(t)
    in lp(i)([]))

let u78 (i: Int) =
    i
    |> k78
    |> joined

let k79 (i: Int) =
    (let recursive lp n st =
        if n == 0
        then st
        else
            let r = rec(n)
            in
                match r.tags with
                    | _ :: t -> lp(n - 1)(tx(n) :: t)
                    | [] -> lp(n - 1)(st)
    in lp(i)([]))

let u79 (i: Int) =
    i
    |> k79
    |> joined

let k80 (i: Int) =
    (let recursive lp n st =
        if n == 0
        then st
        else
            let r = rec(n)
            in
                lp(n - 1)(if n == 2
                then r.tags
                else [tx(n)])
    in lp(i)([]))

let u80 (i: Int) =
    i
    |> k80
    |> joined

let k81 (i: Int) =
    (let recursive lp n st =
        if n == 0
        then st
        else
            let r = rec(n)
            in lp(n - 1)((r with name = tx(n)))
    in
        9
        |> rec
        |> lp(i))

let u81 (i: Int) =
    (let w = k81(i)
    in joined(w.tags) + w.go(2) + w.name)

let recursive rows (us: List(Int -> Str)) (acc: Str) =
    match us with
        | [] -> acc
        | u :: rest -> rows(rest)(acc + u(2) + "," + u(3) + ";")

""
|> rows([u59, u60, u61, u62, u63, u64, u65, u66, u67, u75, u76, u77, u78, u79, u80, u81])
|> Ashes.IO.print
