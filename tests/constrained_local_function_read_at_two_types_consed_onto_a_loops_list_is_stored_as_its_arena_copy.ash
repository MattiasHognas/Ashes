// expect: 0;0|1000/22ab1!;22ab1!|1000/46ab2!;46ab2!|1000/16673332ab1000!;16673332ab1000!|1000/126,126
// A loop inside a constrained function conses another constrained function onto its accumulator,
// whose element type keeps the body's variables. The cell stores the arena copy of the closure the
// evidence application gave and releases the counted one: once and twice per iteration, on one
// branch only, with the head of the accumulator called while the loop still grows it, at zero, one,
// two and many iterations, the list read twice after a thousand further allocations. The last two
// numbers are a loop of a type variable and one whose element type is concrete. The local function
// is also read at Str, so it stays generalized and takes its dictionary.
let textOf (r: (Str, Str)) =
    match r with
        | (z, _) -> z

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let show (r: (Int, Str)) =
    match r with
        | (v, t) -> Ashes.Text.fromInt(v) + t

let make (xs: List(Str)) (count: Int) =
    (let tag =
        match xs with
            | h :: _ -> h + "!"
            | [] -> "none"
    in
        let pairUp x = (x + x, tag)
        in
            let recursive go n acc =
                if n == 0
                then acc
                else
                    if n % 3 == 0
                    then
                        match acc with
                            | f :: _ ->
                                match f(n) with
                                    | (_, t) ->
                                        if t == "none"
                                        then go(n - 1)(acc)
                                        else go(n - 1)(pairUp :: acc)
                            | [] -> go(n - 1)(acc)
                    else go(n - 1)(pairUp :: pairUp :: acc)
            in
                let r : List(Int -> (Int, Str)) = go(count)([])
                in
                    if textOf(pairUp("z")) == "zz"
                    then r
                    else [])

let recursive total (fs: List(Int -> (Int, Str))) (sum: Int) (last: Str) =
    match fs with
        | [] -> Ashes.Text.fromInt(sum) + last
        | f :: rest ->
            sum
            |> f
            |> show
            |> total(rest)(sum + 1)

let once count =
    (let kept = make(["ab" + Ashes.Text.fromInt(count), "cd"])(count)
    in
        let len =
            []
            |> churn(1000)
            |> Ashes.Collection.List.length
        in total(kept)(0)("") + ";" + total(kept)(0)("") + "|" + Ashes.Text.fromInt(len))

let label = "z" + Ashes.Text.fromInt(9)

let double x = (x + x, label)

let recursive goOpen n acc =
    if n == 0
    then acc
    else goOpen(n - 1)(double :: acc)

let recursive goInt (n: Int) (acc: List(Int -> (Int, Str))) =
    if n == 0
    then acc
    else goInt(n - 1)(double :: acc)

let recursive walk (fs: List(Int -> (Int, Str))) (sum: Int) =
    match fs with
        | [] -> sum
        | f :: rest ->
            match f(sum) with
                | (v, t) -> walk(rest)((v + Ashes.Text.byteLength(t)) % 1000)

let open =
    1
    |> walk(goOpen(1000)([]))
    |> Ashes.Text.fromInt

let concrete =
    1
    |> walk(goInt(1000)([]))
    |> Ashes.Text.fromInt

Ashes.IO.print(once(0) + "/" + once(1) + "/" + once(2) + "/" + once(1000) + "/" + open + "," + concrete)
