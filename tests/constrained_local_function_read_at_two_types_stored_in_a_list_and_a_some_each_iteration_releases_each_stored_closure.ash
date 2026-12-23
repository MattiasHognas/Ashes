// expect: 1007893
// A constrained local function read at a concrete type into an annotated list and a Some, built
// afresh on each of 1,000 iterations: each stored closure is the arena copy of the one its
// dictionary stage built, which is released. The function is also read at Str, so it stays
// generalized and takes its dictionary.
let textOf (r: (Str, Str)) =
    match r with
        | (z, _) -> z

let show (r: (Int, Str)) =
    match r with
        | (v, t) -> Ashes.Text.fromInt(v) + t

let make (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "!"
            | [] -> "none"
    in
        let pairUp x = (x + x, tag)
        in
            let l : List(Int -> (Int, Str)) = [pairUp, pairUp]
            in
                let s : Maybe(Int -> (Int, Str)) = Some(pairUp)
                in
                    if textOf(pairUp("z")) == "zz"
                    then (l, s)
                    else ([], s))

let recursive go n acc =
    if n == 0
    then acc
    else
        match make([Ashes.Text.fromInt(n) + "x"]) with
            | (f :: _, Some(g)) ->
                match (f(n), g(1)) with
                    | ((a, _), (b, t)) -> go(n - 1)(acc + a + b + Ashes.Text.byteLength(t))
            | _ -> go(n - 1)(acc)

0
|> go(1000)
|> Ashes.Text.fromInt
|> Ashes.IO.print
