// expect: 0=12 1=6 2=6 3=6 100000=19 rounds=7699
// A loop returning, at its exit, a closure out of its closure list beside a call's closure, beside
// a closure out of a second list, and beside both: each is the caller's, answered once and
// released once. With 0, 1, 2, 3 and 100,000 steps, kept in a list and called after 1,000
// further allocations.
let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let mk (s: Str) =
    given (u: Unit) -> s + "d"

let recursive walkCall (xs: List(Str)) (fs: List(Unit -> Str)) =
    match xs with
        | [] ->
            match fs with
                | f :: _ -> f
                | [] -> mk("call")
        | x :: rest ->
            walkCall(rest)((given (u: Unit) -> x + "c") :: fs)

let recursive walkTwo (xs: List(Str)) (fs: List(Unit -> Str)) (gs: List(Unit -> Str)) =
    match xs with
        | [] ->
            match fs with
                | _ :: f :: _ -> f
                | _ ->
                    match gs with
                        | g :: _ -> g
                        | [] ->
                            given (u: Unit) -> "two"
        | x :: rest ->
            walkTwo(rest)(gs)((given (u: Unit) -> x + "t") :: fs)

let recursive walkOwn (xs: List(Str)) (fs: List(Unit -> Str)) (gs: List(Unit -> Str)) =
    match xs with
        | [] ->
            match fs with
                | f :: _ -> f
                | [] ->
                    match gs with
                        | g :: _ -> g
                        | [] -> mk("own")
        | x :: rest ->
            walkOwn(rest)(gs)((given (u: Unit) -> x + "w") :: fs)

let recursive total (fs: List(Unit -> Str)) (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest ->
            total(rest)(acc + Ashes.Text.byteLength(f(Unit)))

let recursive rounds (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        rounds(i - 1)(acc + Ashes.Text.byteLength(walkCall(build(i % 3)([]))([])(Unit)) + Ashes.Text.byteLength(walkTwo(build(i % 5)([]))([])([])(Unit)) + Ashes.Text.byteLength(walkOwn(build(i % 4)([]))([])([])(Unit)))

let kept (n: Int) =
    (let fs =
        [walkCall(build(n)([]))([]), walkTwo(build(n)([]))([])([]), walkOwn(build(n)([]))([])([])]
    in
        let k =
            []
            |> build(1000)
            |> Ashes.Collection.List.length
        in Ashes.Text.fromInt(n) + "=" + Ashes.Text.fromInt(total(fs)(0) + k - 1000))

Ashes.IO.print(kept(0) + " " + kept(1) + " " + kept(2) + " " + kept(3) + " " + kept(100000) + " rounds=" + Ashes.Text.fromInt(rounds(1000)(0)))
