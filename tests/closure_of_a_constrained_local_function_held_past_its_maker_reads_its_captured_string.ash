// expect: 150,8150,6150,4150,20 2550,6150,4150,20 21,21,21,23,22,21,41,61,62,1000
// A function returns a closure over a constrained local function (`l = make(tag)`, used at the type of
// its argument) whose captured string decides the result. The closure is held as a loop's parameter
// (hold), in lets, Some, a pair, a list and another closure, and called after further allocations; a
// closure released with its maker's call jumped into a freed cell. Leaves 54 cells live, which is
// not what the test is for.
let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let make (tag: Str) =
    (let pairUp x = (x + x, tag)
    in pairUp)

let pick (u: Int) =
    (let l = make("t" + Ashes.Text.fromInt(u))
    in
        let f n =
            given (acc) ->
                match l(n) with
                    | (v, t) ->
                        if Ashes.Text.byteLength(t) == 3
                        then acc + v
                        else acc
        in
            if u > 1
            then f(u)
            else
                given (acc) -> f(1)(acc) + 100)

let pickAlways (u: Int) =
    (let l = make("t" + Ashes.Text.fromInt(u))
    in
        let f n =
            given (acc) ->
                match l(n) with
                    | (v, t) ->
                        if Ashes.Text.byteLength(t) == 3
                        then acc + v
                        else acc
        in f(u))

let recursive hold (i: Int) (f: Int -> Int) (acc: Str) =
    if i <= 0
    then
        acc + Ashes.Text.fromInt(f(0))
    else
        let s =
            1
            |> f
            |> Ashes.Text.fromInt
        in
            let noise =
                []
                |> churn(50)
                |> Ashes.Collection.List.length
            in
                hold(i - 1)(pick(i * 10))(acc + s + Ashes.Text.fromInt(noise) + ",")

let read f =
    Ashes.Text.fromInt(f(1)) + ","

let nested (n: Int) =
    (let f =
        let g = pickAlways(n)
        in
            let pad =
                []
                |> churn(20)
                |> Ashes.Collection.List.length
            in g
    in
        let noise =
            []
            |> churn(200)
            |> Ashes.Collection.List.length
        in read(f))

let boxed (n: Int) =
    (let b =
        let pad =
            []
            |> churn(20)
            |> Ashes.Collection.List.length
        in
            n
            |> pick
            |> Some
    in
        let noise =
            []
            |> churn(200)
            |> Ashes.Collection.List.length
        in
            match b with
                | Some(f) -> read(f)
                | None -> "none")

let pairOf (n: Int) = (pick(n), pick(n + 1))

let paired (n: Int) =
    match pairOf(n) with
        | (f, g) ->
            let noise =
                []
                |> churn(200)
                |> Ashes.Collection.List.length
            in read(f) + read(g)

let again (n: Int) = pickAlways(n)

let further (n: Int) =
    (let f = again(n)
    in
        given (x) -> f(x) + 1)

let recursive collect (i: Int) (acc: List(Int -> Int)) =
    if i <= 0
    then acc
    else
        let pad =
            []
            |> churn(20)
            |> Ashes.Collection.List.length
        in collect(i - 1)(pick(i * 10) :: acc)

let recursive runAll (fs: List(Int -> Int)) (acc: Str) =
    match fs with
        | [] -> acc
        | f :: rest -> runAll(rest)(acc + read(f))

let listed (n: Int) =
    (let fs = collect(n)([])
    in
        let noise =
            []
            |> churn(200)
            |> Ashes.Collection.List.length
        in runAll(fs)(""))

let recursive many (i: Int) (acc: Str) =
    if i <= 0
    then acc
    else
        let s =
            nested(i * 10) + boxed(i * 10) + paired(i * 10) + read(further(i * 10)) + listed(3)
        in many(i - 1)(s)

let held = further(30)

let out = many(3)("")

let noise =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(hold(4)(pick(9))("") + " " + hold(3)(pickAlways(12))("") + " " + out + read(held) + Ashes.Text.fromInt(noise))
