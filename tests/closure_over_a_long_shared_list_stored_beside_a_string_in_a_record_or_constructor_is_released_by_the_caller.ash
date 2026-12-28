// expect: used! 0/0/0/0 3/3/4/4 6/6/8/10 3000/3000/4000/5000 1017
// A closure over one new cell on a long shared list is stored in a record beside a string and in a
// constructor beside a string, of a type that also has a constructor without a closure. The
// closure is not copied for the long list: the arena value holds it counted and the caller that
// asks releases it, while a value built without a closure is a counted one that owns itself. A
// loop over a holder of a closure and a number runs beside them and releases each round's closure
// at its back edge. Loops of 0, 1, 2 and 1,000 calls; values kept in lists and read after 1,000
// further allocations.
// Closures over a list of one new cell on a list their maker keeps, consed onto an accumulator, put
// into a list by a call, and paired in a tuple another closure captures. Beside a declining thunk
// each is copied into the arena with the short list it captures, and released. A long shared list
// is never copied for one new cell. Loops of 0, 1, 2 and 1,000 closures keep them all in a list,
// called again after 1,000 further allocations.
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

type J =
    | name: Str
    | run: Str -> Str

type N =
    | Named(Str, Str -> Str)
    | Plain(Str)

type Holder =
    | Holder(Str -> Str, Int)

let size (s: Str) = Ashes.Text.byteLength(s)

let inJ xs = J(name = "j", run = mk(xs))

let inN xs =
    xs
    |> mk
    |> Named("n")

let inHolder xs =
    Holder(mk(xs))(2)

let useJ (j: J) =
    size(j.run("/")) + size(j.name)

let useN v =
    match v with
        | Named(s, f) ->
            size(f("/")) + size(s)
        | Plain(s) -> size(s)

let useHolder h =
    match h with
        | Holder(f, k) ->
            size(f("/")) + k

let recursive loopJ xs (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        loopJ(xs)(i - 1)(acc + useJ(inJ(xs)))

let recursive loopN xs (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        loopN(xs)(i - 1)(acc + useN(inN(xs)))

let recursive loopH xs (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        loopH(xs)(i - 1)(acc + useHolder(inHolder(xs)))

let recursive keepJ xs (i: Int) acc =
    if i <= 0
    then acc
    else keepJ(xs)(i - 1)(inJ(xs) :: acc)

let recursive keepN xs (i: Int) acc =
    if i <= 0
    then acc
    else
        keepN(xs)(i - 1)((if i % 2 == 0
        then inN(xs)
        else Plain("p")) :: acc)

let recursive sumJ js (acc: Int) =
    match js with
        | [] -> acc
        | j :: rest -> sumJ(rest)(acc + useJ(j))

let recursive sumN ns (acc: Int) =
    match ns with
        | [] -> acc
        | v :: rest -> sumN(rest)(acc + useN(v))

let long = build(300)([])

let row (n: Int) =
    Ashes.Text.fromInt(loopJ(long)(n)(0)) + "/" + Ashes.Text.fromInt(loopN(long)(n)(0)) + "/" + Ashes.Text.fromInt(loopH(long)(n)(0)) + "/" + Ashes.Text.fromInt(sumJ(keepJ(long)(n)([]))(0) + sumN(keepN(long)(n)([]))(0))

let heldJ = keepJ(long)(3)([])

let heldN = keepN(long)(4)([])

let churn =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(usedThunk(0) + " " + row(0) + " " + row(1) + " " + row(2) + " " + row(1000) + " " + Ashes.Text.fromInt(sumJ(heldJ)(churn) + sumN(heldN)(0)))
