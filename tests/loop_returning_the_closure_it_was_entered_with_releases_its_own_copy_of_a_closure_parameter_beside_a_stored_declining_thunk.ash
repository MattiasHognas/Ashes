// expect: used! 22421000;42621000;42621000;42621000;31000;41000;41000;41000;1016 22421000;42621000;42621000;42621000;31000;41000;41000;41000;1016
// A loop over closure parameters builds a wrapper closure over them in every turn and returns
// the wrapper parameter. Called with closures the caller copied into the arena, it makes counted
// copies of them where it is entered. A call that takes no turn, or hands the wrapper it was
// entered with on unchanged, returns a closure that existed before the call: the loop releases its
// own copies. The caller's own wrapper over a closure it also hands in, a closure built where the
// loop stops, and the parameter itself returned are read as well. The result is bound and called
// after 1,000 further allocations, and kept in a list. Lists of 5 and 50 elements; 0, 1, 2 and
// 100,000 turns.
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

let recursive two (i: Int) (a: Str -> Str) (w: Str -> Str) xs =
    if i <= 0
    then w
    else
        let next = mk(xs)
        in
            two(i - 1)(next)(given (u) -> a(u) + next(u))(xs)

let recursive same (i: Int) (a: Str -> Str) (w: Str -> Str) xs =
    if i <= 0
    then w
    else
        let next = mk(xs)
        in same(i - 1)(next)(w)(xs)

let recursive stop (i: Int) (a: Str -> Str) (w: Str -> Str) xs =
    if i <= 0
    then
        given (u) -> a(u) + w(u)
    else
        let next = mk(xs)
        in
            stop(i - 1)(next)(given (u) -> a(u) + next(u))(xs)

let recursive first (i: Int) (a: Str -> Str) (w: Str -> Str) xs =
    if i <= 0
    then a
    else
        let next = mk(xs)
        in first(i - 1)(w)(next)(xs)

let short (s: Str) =
    s
    |> Ashes.Text.byteLength
    |> Ashes.Text.fromInt

let later (size: Int) (n: Int) =
    (let big = build(size)([])
    in
        let f =
            two(n)(mk(big))(mk("z" :: big))(big)
        in
            let g =
                same(n)(mk(big))(mk("zz" :: big))(big)
            in
                let h =
                    stop(n)(mk(big))(mk(big))(big)
                in
                    let k =
                        first(n)(mk("z" :: big))(mk(big))(big)
                    in
                        let z = noise(1000)([])
                        in
                            short(f("t")) + short(g("s")) + short(h("p")) + short(k("f")) + Ashes.Text.fromInt(z) + ";")

let own (size: Int) (n: Int) =
    (let big = build(size)([])
    in
        let a = mk(big)
        in
            let g =
                two(n)(a)(given (u) -> a(u) + "!")(big)
            in
                let z = noise(1000)([])
                in
                    short(g("o")) + Ashes.Text.fromInt(z) + ";")

let madeTwo (size: Int) (n: Int) =
    (let big = build(size)([])
    in
        two(n)(mk(big))(mk("z" :: big))(big))

let madeSame (size: Int) (n: Int) =
    (let big = build(size)([])
    in
        same(n)(mk(big))(mk("z" :: big))(big))

let kept (size: Int) =
    (let fs = [madeTwo(size)(0), madeTwo(size)(1), madeTwo(size)(2), madeSame(size)(0), madeSame(size)(1), madeSame(size)(1000)]
    in
        let z = noise(1000)([])
        in Ashes.Text.fromInt(runAll(0)(fs) + z))

let rows (size: Int) = later(size)(0) + later(size)(1) + later(size)(2) + later(size)(100000) + own(size)(0) + own(size)(1) + own(size)(2) + own(size)(100000) + kept(size)

Ashes.IO.print(usedThunk(0) + " " + rows(5) + " " + rows(50))
