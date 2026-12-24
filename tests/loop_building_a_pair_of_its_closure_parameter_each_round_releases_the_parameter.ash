// expect: used! 1400 1200 1700 1700 1215 2750
let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later: its label is held by data, so it
// declines every function type it may be.
let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used")]

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)("b" + Ashes.Text.fromInt(i) :: acc)

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (x: Int) -> x + Ashes.Collection.List.length(xs))

type Two =
    | Two(Int -> Int, Int -> Int)

let recursive paired (n: Int) (sum: Int) (a: Int -> Int) (b: Int -> Int) =
    (let t =
        let c = mk(n % 4)
        in (c, b)
    in
        match t with
            | (f, g) ->
                if n <= 0
                then (f, g)
                else paired(n - 1)(sum + f(1) + g(sum % 3))(b)(a))

let recursive renamed (n: Int) (sum: Int) (a: Int -> Int) (b: Int -> Int) =
    (let e = b
    in
        let t =
            let c = mk(n % 4)
            in (c, e)
        in
            match t with
                | (f, g) ->
                    if n <= 0
                    then (f, g)
                    else renamed(n - 1)(sum + f(1) + g(sum % 3))(b)(a))

let recursive constructed (n: Int) (sum: Int) (a: Int -> Int) (b: Int -> Int) =
    (let t =
        let c = mk(n % 4)
        in Two(c)(b)
    in
        match t with
            | Two(f, g) ->
                if n <= 0
                then (f, g)
                else constructed(n - 1)(sum + f(1) + g(sum % 3))(g)(a))

let recursive renamedConstructed (n: Int) (sum: Int) (a: Int -> Int) (b: Int -> Int) =
    (let e = b
    in
        let t =
            let c = mk(n % 4)
            in Two(c)(e)
        in
            match t with
                | Two(f, g) ->
                    if n <= 0
                    then (f, g)
                    else renamedConstructed(n - 1)(sum + f(1) + g(sum % 3))(b)(a))

let recursive summed (n: Int) (sum: Int) (a: Int -> Int) (b: Int -> Int) =
    (let t =
        let c = mk(n % 4)
        in (c, b)
    in
        match t with
            | (f, g) ->
                if n <= 0
                then sum
                else summed(n - 1)(sum + f(1) + g(sum % 3))(b)(a))

let recursive handedOn (n: Int) p (b: Int -> Int) =
    match p with
        | (f, g) ->
            if n <= 0
            then (f, g)
            else
                g(1) % 3
                |> mk
                |> handedOn(n - 1)((b, f))

let sum p =
    match p with
        | (f, g) -> f(1) * 10 + g(1)

let recursive rep call (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else rep(call)(i - 1)(acc + call(i))

let hundred call =
    " " + Ashes.Text.fromInt(rep(call)(100)(0))

let usedThunk =
    match storedThunks with
        | t :: _ -> t(0)
        | [] -> "none"

Ashes.IO.print(usedThunk + hundred(given (_i) ->
    3
    |> mk
    |> paired(0)(0)(mk(0))
    |> sum) + hundred(given (_i) ->
    1
    |> mk
    |> renamed(0)(0)(mk(4))
    |> sum) + hundred(given (_i) ->
    1
    |> mk
    |> constructed(1)(0)(mk(6))
    |> sum) + hundred(given (_i) ->
    1
    |> mk
    |> renamedConstructed(3)(0)(mk(6))
    |> sum) + hundred(given (i) ->
    2
    |> mk
    |> summed(i % 6)(0)(mk(1))) + hundred(given (i) ->
    3
    |> mk
    |> handedOn(i % 4)((mk(1), mk(2)))
    |> sum))
