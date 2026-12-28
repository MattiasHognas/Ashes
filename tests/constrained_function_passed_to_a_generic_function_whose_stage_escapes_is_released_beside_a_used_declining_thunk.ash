// expect: used! 11 11 11 11 11 11 11 11 11t7 11r111r10r1 0 11 1100000 16679 1000
// A constrained function read at its evidence and passed to a generic function whose stage keeps it
// (`let h = apply(clear)`, `apply f x = f(x)`): the escaping stage has no normalizer for a capture
// of an open function type, so the counted closure, its environment and its captures stayed live on
// every call of `h`. The stage is handed the closure's arena copy. One and two such arguments, a
// stage over a stage, behind a let and a let of a stage, an arm of a conditional, a stage at a
// concrete type returned bare and in a constructor, a captured string, 0, 1 and 100,000 calls, a
// let read by two stages and again by its scope; read after 1,000 further allocations. Beside a used
// declining thunk.
type Box =
    | Box(Int)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

implement BitXor(Box) =
    | bitXor =
        given (left) ->
            given (right) ->
                match (left, right) with
                    | (Box(x), Box(y)) -> Box((x ^ y) + 11)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let cancel : Unit -> a -> a requires {BitXor(a)} =
    given (_marker) ->
        given (value) -> value ^ value

let clear = cancel(Unit)

let apply f x = f(x)

let compose f g x =
    x
    |> f
    |> g

let atBox (f: Box -> Box) = f

let open b =
    match b with
        | Box(n) -> Ashes.Text.fromInt(n)

let one = apply(clear)

let two = compose(clear)(clear)

let staged = apply(one)

let behindLet =
    (let c = clear
    in apply(c))

let behindStageLet =
    (let c = one
    in apply(c))

let chosen =
    if 1 > 0
    then apply(clear)
    else clear

let concrete (u: Int) =
    clear
    |> apply
    |> atBox

let wrapped (u: Int) =
    clear
    |> apply
    |> atBox
    |> Some

let unwrap value =
    match value with
        | Some(f) ->
            Box(5)
            |> f
            |> open
        | None -> "none"

let tagged (tag: Str) =
    (let twice x = (x ^ x, tag)
    in twice)

let top = tagged("t" + Ashes.Text.fromInt(7))

let overTop = apply(top)

let shown (u: Int) =
    match overTop(Box(u)) with
        | (b, t) -> open(b) + t

let shared (u: Int) =
    (let l = tagged("r" + Ashes.Text.fromInt(u))
    in
        let k = apply(l)
        in
            let m = apply(l)
            in
                match (k(Box(u)), m(Box(u)), l(u)) with
                    | ((a, s), (b, t), (n, w)) -> open(a) + s + open(b) + t + Ashes.Text.fromInt(n) + w)

let recursive callOne (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        match one(Box(i)) with
            | Box(n) -> callOne(i - 1)(acc + n)

let recursive callShared (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        callShared(i - 1)(acc + Ashes.Text.byteLength(shared(i)))

let stage = concrete(1)

let kept =
    open(one(Box(1))) + " " + open(two(Box(2))) + " " + open(staged(Box(3))) + " " + open(behindLet(Box(4))) + " " + open(behindStageLet(Box(5))) + " " + open(chosen(Box(6))) + " " + open(stage(Box(7))) + " " + unwrap(wrapped(1)) + " " + shown(1) + " " + shared(1)

let counts =
    Ashes.Text.fromInt(callOne(0)(0)) + " " + Ashes.Text.fromInt(callOne(1)(0)) + " " + Ashes.Text.fromInt(callOne(100000)(0)) + " " + Ashes.Text.fromInt(callShared(1000)(0))

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(0) + " " + kept + " " + counts + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
