// expect: 1004893
// A constrained local function read out of a constrained tuple value (`p = (pairUp, 1)`) and
// returned, on each of 1,000 iterations: the tuple's element is the arena copy of the closure
// its dictionary stage built, and the captured string is released with its let.
let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let run (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h
            | [] -> "none"
    in
        let pairUp x = (x + x, tag)
        in
            let p = (pairUp, 1)
            in
                match p with
                    | (f, _) -> f)

let recursive go n acc =
    if n == 0
    then acc
    else
        match run([Ashes.Text.fromInt(n) + "q"])(n) with
            | (v, t) -> go(n - 1)(acc + v + Ashes.Text.byteLength(t))

0
|> go(1000)
|> Ashes.Text.fromInt
|> Ashes.IO.print
