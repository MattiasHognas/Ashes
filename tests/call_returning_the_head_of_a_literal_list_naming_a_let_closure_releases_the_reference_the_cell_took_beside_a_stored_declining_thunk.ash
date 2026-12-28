// expect: used! 0 10 20 10000 10
// A let's counted closure, of a function type a stored thunk declines, is named in a literal list
// handed to a call that returns the list's head (`let o = mk(xs) in pick([o])`). The literal's
// arena cell takes a reference of its own; the call's result is a bare closure that owns nothing,
// so the reference was kept for good, the closure with the list it captures on every call.
let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later: its label is held by data, so it
// declines every function type it may be.
let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let headLen xs =
    match xs with
        | x :: _ -> Ashes.Text.byteLength(x)
        | [] -> 0

let push x xs = x :: xs

let mk (xs: List(Str)) =
    (let ys = push("q")(xs)
    in
        given (k: Str) ->
            k + Ashes.Text.fromInt(headLen(ys)))

let recursive runAll (acc: Int) (fs: List(Str -> Str)) =
    match fs with
        | [] -> acc
        | f :: rest ->
            runAll(acc + Ashes.Text.byteLength(f("/")))(rest)

let recursive noise (i: Int) acc =
    if i <= 0
    then Ashes.Collection.List.length(acc)
    else noise(i - 1)(Ashes.Text.fromInt(i) :: acc)

let pick (fs: List(Str -> Str)) =
    match fs with
        | v :: _ -> v
        | [] ->
            given (k: Str) -> k

let pickOr (fs: List(Str -> Str)) (w: Str -> Str) =
    match fs with
        | v :: _ -> v
        | [] -> w

let second (fs: List(Str -> Str)) =
    match fs with
        | _ :: v :: _ -> v
        | _ ->
            given (k: Str) -> k

let passOn (o: Str -> Str) = pick([o])

let one (size: Int) (i: Int) =
    (let big = build(size)([])
    in
        let w = mk(big)
        in
            let o = mk("o" :: big)
            in
                let f = pick([o])
                in
                    let g = pickOr([o])(w)
                    in
                        let h = second([w, o])
                        in
                            let p = passOn(o)
                            in
                                let z = noise(1000)([])
                                in
                                    Ashes.Text.byteLength(f("d")) + Ashes.Text.byteLength(g("e")) + Ashes.Text.byteLength(h("f")) + Ashes.Text.byteLength(p("g")) + Ashes.Text.byteLength(pick([o])("h")) + z - 1000 + i - i)

let recursive rounds (size: Int) (i: Int) (acc: Int) =
    if i == 0
    then acc
    else rounds(size)(i - 1)(acc + one(size)(i))

Ashes.IO.print(usedThunk(0) + " " + Ashes.Text.fromInt(rounds(5)(0)(0)) + " " + Ashes.Text.fromInt(rounds(5)(1)(0)) + " " + Ashes.Text.fromInt(rounds(0)(2)(0)) + " " + Ashes.Text.fromInt(rounds(5)(1000)(0)) + " " + Ashes.Text.fromInt(one(50000)(1)))
