// expect: used!t0at0bt0ct0bt0ct0t0at0bt0ct0st0t0at0bt0ct0bt0ct0bt0ct0at0bt0ct0at0bt0c1000|wrinpmlt1bt1ct1bt1ct1at1bt1ct1at1bt1c1000|Ot900,t901 Et901 w 1000|Ot0,t1 Ot100,t101 t0bt0c 1000|Et1 Ot100,t101 t0bt0c 1000|Et1 Ot100,t101 t998bt998c 1000
// An arm that answers with the result of a call a let inside it named, where the callee may hand
// back its argument or a part of it and the argument is a part of the matched value: the matched
// value lives as long as the result. Recursion and helpers, the argument whole, its tail, a part
// of a part, the result used once, twice and three times, over 0, 1, 2 and 1,000 rounds, read
// after 1,000 further allocations.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

type Item =
    | name: Str
    | parts: List(Str)

type Shape =
    | Leaf(Str)
    | Node(Str, List(Str))

let tx i = "t" + Ashes.Text.fromInt(i)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(tx(n) :: acc)

let recursive count xs (acc: Int) =
    match xs with
        | [] -> acc
        | _ :: rest -> count(rest)(acc + 1)

let mk i =
    if i % 2 == 0
    then Ok([tx(i), tx(i + 1)])
    else
        i
        |> tx
        |> Error

let show v =
    match v with
        | Ok(js) -> "O" + Ashes.Text.join(",")(js)
        | Error(e) -> "E" + e

let mks i = [mk(i), mk(i + 100)]

let recursive deep i n st =
    if i == n
    then st
    else
        match mks(i) with
            | x :: _ ->
                let r = deep(i + 1)(n)(x)
                in
                    if i % 3 == 2
                    then st
                    else r
            | _ -> st

let recursive second i n st =
    if i == n
    then st
    else
        match mks(i) with
            | _ :: x :: _ ->
                let r = second(i + 1)(n)(x)
                in
                    if i % 2 == 0
                    then r
                    else st
            | _ -> st

let same i v =
    if i < 0
    then v
    else v

let tailOf i (xs: List(Str)) =
    match xs with
        | _ :: rest ->
            if i < 0
            then xs
            else rest
        | [] -> xs

let texts i = [tx(i) + "a", tx(i) + "b", tx(i) + "c"]

let lists i = [texts(i), texts(i + 1)]

let pairs i = [(tx(i), texts(i)), (tx(i + 1), texts(i + 1))]

let items i = [Item(name = tx(i), parts = texts(i)), Item(name = tx(i + 1), parts = [])]

let maybes i = [Some(tx(i) + "s"), None]

let shapes i =
    [i
    |> texts
    |> Node(tx(i)), i
    |> tx
    |> Leaf]

let whole i (st: Str) =
    match texts(i) with
        | x :: _ ->
            let r = same(i)(x)
            in
                if i % 2 == 0
                then r
                else st
        | _ -> st

let rest i (st: List(Str)) =
    match lists(i) with
        | x :: _ ->
            let r = tailOf(i)(x)
            in
                if i % 2 == 0
                then r
                else st
        | _ -> st

let inner i (st: List(Str)) =
    match pairs(i) with
        | (_, ys) :: _ ->
            let r = tailOf(i)(ys)
            in
                if i % 2 == 0
                then r
                else st
        | _ -> st

let record i st =
    match items(i) with
        | x :: _ ->
            let r = same(i)(x)
            in
                if i % 2 == 0
                then r
                else st
        | _ -> st

let maybe i st =
    match maybes(i) with
        | x :: _ ->
            let r = same(i)(x)
            in
                if i % 2 == 0
                then r
                else st
        | _ -> st

let shape i st =
    match shapes(i) with
        | x :: _ ->
            let r = same(i)(x)
            in
                if i % 2 == 0
                then r
                else st
        | _ -> st

let twice i =
    match lists(i) with
        | x :: _ ->
            let r = tailOf(i)(x)
            in (r, r)
        | _ -> ([], [])

let thrice i =
    match lists(i) with
        | x :: _ ->
            let r = same(i)(x)
            in [r, r, r]
        | _ -> []

let recursive walk i n acc =
    if i == n
    then acc
    else
        match lists(i) with
            | x :: _ ->
                let r = tailOf(i)(x)
                in
                    walk(i + 1)(n)(if i % 2 == 0
                    then r
                    else acc)
            | _ -> acc

let cat = Ashes.Text.join("")

let one i =
    (let a = whole(i)("w")
    in
        let b = rest(i)(["r"])
        in
            let c = inner(i)(["i"])
            in
                let d = record(i)(Item(name = "n", parts = ["p"]))
                in
                    let e = maybe(i)(Some("m"))
                    in
                        let f = shape(i)(Leaf("l"))
                        in
                            let g = twice(i)
                            in
                                let h = thrice(i)
                                in
                                    let junk = churn(1000)([])
                                    in
                                        a + cat(b) + cat(c) + d.name + cat(d.parts) + (match e with
                                            | Some(s) -> s
                                            | None -> "-") + (match f with
                                            | Leaf(s) -> s
                                            | Node(s, ps) -> s + cat(ps)) + (match g with
                                            | (p, q) -> cat(p) + cat(q)) + (match h with
                                            | p :: q :: _ -> cat(p) + cat(q)
                                            | _ -> "") + Ashes.Text.fromInt(count(junk)(0)))

let run n =
    (let a =
        900
        |> mk
        |> deep(0)(n)
    in
        let b =
            901
            |> mk
            |> second(0)(n)
        in
            let c = walk(0)(n)(["w"])
            in
                let junk = churn(1000)([])
                in
                    show(a) + " " + show(b) + " " + cat(c) + " " + Ashes.Text.fromInt(count(junk)(0)))

Ashes.IO.print(usedThunk(Unit) + one(0) + "|" + one(1) + "|" + run(0) + "|" + run(1) + "|" + run(2) + "|" + run(1000))
