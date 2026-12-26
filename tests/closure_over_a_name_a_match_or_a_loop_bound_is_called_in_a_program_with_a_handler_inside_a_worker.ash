// expect: ,p01,none,1233,13ci114,1511/t11,p111,12,233,121i113i2124,1211612/t21t21,p2121,12,33,123i21231234c,1231123123/g4g4t31,p31231,12,empty3,123411233ci44,12512341234/g4g4t401t401,p401,none,1233,1i403i4114,125s1/
// A match arm or a loop's exit returns a closure over a name it matched, and a loop keeps its closure
// parameter in a list. The closures are called after the matched value's scope and 200 further
// allocations, in a program one of whose parallel workers installs a handler that works on after resuming.
// Outside the general contract; every closure is released all the same.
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

let recursive go_storedparam (i: Int) (f: Int -> Str) (held: List(Int -> Str)) =
    if i <= 0
    then held
    else
        if i % 2 == 0
        then go_storedparam(i - 1)(f)(f :: held)
        else
            go_storedparam(i - 1)(given (k: Int) -> "g" + Ashes.Text.fromInt(k + i))(f :: held)

let recursive callAll (acc: Str) (fs: List(Int -> Str)) =
    match fs with
        | [] -> acc
        | f :: rest -> callAll(acc + f(1))(rest)

let pairOf (n: Int) = ("p" + Ashes.Text.fromInt(n), texts(n % 5)([]))

let pick (n: Int) =
    match pairOf(n) with
        | (s, xs) ->
            given (k: Int) -> s + joinAll("")(xs) + Ashes.Text.fromInt(k)

let headOf (n: Int) =
    match texts(n % 5)([]) with
        | [] ->
            given (k: Int) -> "none"
        | x :: rest ->
            given (k: Int) -> x + Ashes.Text.fromInt(k)

let recursive go_exitpart (i: Int) (xs: List(Str)) =
    match xs with
        | [] ->
            given (k: Int) -> "empty" + Ashes.Text.fromInt(k)
        | x :: rest ->
            if i <= 0
            then
                given (k: Int) -> x + joinAll("")(rest) + Ashes.Text.fromInt(k)
            else go_exitpart(i - 1)(rest)

type Item =
    | Named(Str, List(Str))
    | Call(Int -> Str)

let item (n: Int) =
    if n % 3 == 0
    then
        n % 4
        |> mk
        |> Call
    else
        []
        |> texts(n % 4)
        |> Named("i" + Ashes.Text.fromInt(n))

let part (n: Int) =
    match item(n) with
        | Named(s, xs) ->
            let g =
                given (k: Int) -> s + joinAll("")(xs) + Ashes.Text.fromInt(k)
            in g
        | Call(f) ->
            given (k: Int) -> f(k) + "c"

let shared (xs: List(Str)) (n: Int) =
    match xs with
        | [] ->
            given (k: Int) -> "e"
        | x :: rest ->
            if n % 2 == 0
            then
                given (k: Int) -> x + joinAll("")(rest)
            else
                given (k: Int) -> joinAll("")(xs) + x

let recursive find (fs: List(Int -> Str)) (i: Int) (spare: Int -> Str) =
    match fs with
        | [] ->
            given (k: Int) -> spare(k) + "s"
        | f :: rest ->
            if i <= 0
            then
                given (k: Int) -> f(k) + spare(k + 1)
            else find(rest)(i - 1)(f)

let run (n: Int) =
    (let t = "t" + Ashes.Text.fromInt(n)
    in
        let fs =
            go_storedparam(n % 6)(given (k: Int) -> t + Ashes.Text.fromInt(k))([])
        in
            let p = pick(n)
            in
                let h = headOf(n)
                in
                    let e =
                        []
                        |> texts(3)
                        |> go_exitpart(n % 4)
                    in
                        let xs = texts(n % 5 + 1)([])
                        in
                            let a = shared(xs)(n)
                            in
                                let c = find([mk(1), a, shared(xs)(n + 1), mk(2)])(n % 6)(a)
                                in settle(200)("") + callAll("")(fs) + "," + p(1) + "," + h(2) + "," + e(3) + "," + a(1) + part(n)(3) + part(n + 1)(4) + "," + c(5) + joinAll("")(xs))

capability Ask =
    | ask : Int -> Int

let under (k: Int) =
    handle let a = Ask.ask(k)
    in Ashes.Text.fromInt(a) with
        | Ask.ask(u) ->
            let r = resume(u)
            in r + "."

let ys = Ashes.Task.Parallel.map(under)([1, 2, 3])

let checked =
    if joinAll("")(ys) == "1.2.3."
    then ""
    else "handler"

Ashes.IO.print(checked + run(0) + "/" + run(1) + "/" + run(2) + "/" + run(3) + "/" + run(40) + "/")
