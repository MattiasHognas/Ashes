// expect: start1/start1/212/212/24124/212/2461246
let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(i :: acc)

let recursive texts (i: Int) acc =
    if i <= 0
    then acc
    else texts(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive total (xs: List(Int)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + x)

let recursive joinAll (acc: Str) (xs: List(Str)) =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let same x = x

let noise (k: Int) =
    []
    |> texts(k)
    |> joinAll("")
    |> Ashes.Text.length

let settle (k: Int) (s: Str) =
    if noise(k) < 0
    then "never"
    else s

let mk (n: Int) =
    (let xs = texts(n)([])
    in
        given (k: Int) -> joinAll("")(xs) + Ashes.Text.fromInt(k))

let addTo (xs: List(Str)) (k: Int) = joinAll("")(xs) + Ashes.Text.fromInt(k)

let pairOf (n: Int) = ("p" + Ashes.Text.fromInt(n), texts(n % 5)([]))

let recursive callAll (acc: Str) (fs: List(Int -> Str)) =
    match fs with
        | [] -> acc
        | f :: rest -> callAll(acc + f(1))(rest)

let recursive rebuilt (i: Int) (f: Int -> Str) =
    if i <= 0
    then f
    else
        if i % 3 == 0
        then rebuilt(i - 1)(f)
        else
            rebuilt(i - 1)(given (k: Int) -> "g" + Ashes.Text.fromInt(k + i))

let recursive held (i: Int) (f: Int -> Str) (acc: List(Int -> Str)) =
    if i <= 0
    then acc
    else
        if i % 2 == 0
        then held(i - 1)(f)(f :: acc)
        else
            held(i - 1)(given (k: Int) -> "h" + Ashes.Text.fromInt(k + i))(f :: acc)

let recursive walked (i: Int) (xs: List(Str)) =
    match xs with
        | [] ->
            given (k: Int) -> "empty" + Ashes.Text.fromInt(k)
        | x :: rest ->
            if i <= 0
            then
                given (k: Int) -> x + joinAll("")(rest) + Ashes.Text.fromInt(k)
            else walked(i - 1)(rest)

let step (n: Int) =
    async(let recursive go (i: Int) (xs: List(Str)) (f: Int -> Str) =
        match await Ashes.Task.all([async n]) with
            | Error(_) -> "error"
            | Ok(_) ->
                if i <= 0
                then
                    settle(200)(f(1)) + joinAll("")(xs)
                else
                    let ys = Ashes.Text.fromInt(i) :: xs
                    in
                        let g =
                            given (k: Int) -> joinAll("")(ys) + Ashes.Text.fromInt(k)
                        in
                            match await Ashes.Task.all([async n]) with
                                | Error(_) -> "error"
                                | Ok(_) ->
                                    if i % 2 == 0
                                    then go(i - 1)(ys)(g)
                                    else go(i - 1)(xs)(f)
    in
        go(n % 7)([])(given (k: Int) -> "start" + Ashes.Text.fromInt(k)))

let run (n: Int) =
    match n
    |> step
    |> Ashes.Task.run with
        | Ok(s) -> s
        | Error(_) -> "failed"

Ashes.IO.print(run(0) + "/" + run(1) + "/" + run(2) + "/" + run(3) + "/" + run(5) + "/" + run(10) + "/" + run(41))
