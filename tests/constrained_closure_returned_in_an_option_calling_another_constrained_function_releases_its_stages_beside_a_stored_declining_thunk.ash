// expect: used! 2t10t1 198 198 0 10 20 1000000 2000
// The thunk's closures are kept in a list that is read later, so their type stays out of counted data.
let num (n: Int) = Ashes.Text.fromInt(n)

let make (tag: Str) =
    (let pick : a -> (Int, Str) requires {Ord(a)} =
        given (x) ->
            (if Ord.less(x)(x)
            then 1
            else
                if Eq.equal(x)(x)
                then 2
                else 3, tag)
    in
        let wrapIn : a -> Maybe(a -> (Int, Str)) requires {Ord(a)} =
            given (x) ->
                Some(given (y) ->
                    if Ord.less(y)(x)
                    then pick(y)
                    else
                        if Eq.equal(y)(x)
                        then (0, tag)
                        else pick(x))
        in wrapIn)

let l = make("t" + num(1))

let words = make("w" + num(2))

let use r n =
    match r with
        | Some(f) ->
            match f(n) with
                | (v, t) -> v + Ashes.Text.byteLength(t)
        | None -> 0

let step (n: Int) =
    use(l(n + 1))(n) + use(l(n))(n) + use(l(n))(n + 1)

let recursive loop (s: Int -> Int) n acc =
    if n == 0
    then acc
    else loop(s)(n - 1)(acc + s(n))

let recursive keep (n: Int) acc =
    if n == 0
    then acc
    else keep(n - 1)(l(n) :: acc)

let recursive keepWords n acc =
    if n == 0
    then acc
    else keepWords(n - 1)(words("k" + num(n)) :: acc)

let recursive total rs x acc =
    match rs with
        | [] -> acc
        | r :: tail -> total(tail)(x)(acc + use(r)(x))

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + num(n) :: acc)

let kept = keep(50)([])

let texts = keepWords(50)([])

let single : Maybe(Int -> (Int, Str)) = l(5)

let noise =
    []
    |> churn(2000)
    |> Ashes.Collection.List.length

let shown =
    match single with
        | Some(f) ->
            match (f(4), f(5)) with
                | ((a, s), (b, t)) -> num(a) + s + num(b) + t
        | None -> "none"

let line =
    shown + " " + num(total(kept)(25)(0)) + " " + num(total(texts)("k3")(0)) + " " + num(loop(step)(0)(0)) + " " + num(loop(step)(1)(0)) + " " + num(loop(step)(2)(0)) + " " + num(loop(step)(100000)(0)) + " " + num(noise)

let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | first :: _ -> first
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

Ashes.IO.print(usedThunk(0) + " " + line)
