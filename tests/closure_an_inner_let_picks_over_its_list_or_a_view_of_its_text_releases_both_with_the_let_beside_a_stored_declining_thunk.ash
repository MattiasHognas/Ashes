// expect: 1!w 1233w ext-2002~ext-2002~ 1!1! 123last4. -tail~. 1!. ext-2002~ext-2002~1!1!12331233 20558used!
// An inner let builds a list and a text, and its result is a closure over the list, over the rest of the
// text after its first character, or one a call returned; the closure is captured by another, called
// twice, or kept past 1,000 further allocations, when the list and the text are gone.
// Beside a stored declining thunk.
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

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let countOf xs =
    given (u: Unit) ->
        joinAll("")(xs) + Ashes.Text.fromInt(Ashes.Collection.List.length(xs))

let headOf xs =
    (let h =
        match xs with
            | x :: _ -> x
            | [] -> "none"
    in
        given (u: Unit) -> h + "!")

// The rest is a view of the text's bytes.
let restOf (s: Str) =
    match Ashes.Text.uncons(s) with
        | None -> "empty"
        | Some((c, tail)) -> tail

let overText (s: Str) =
    given (u: Unit) -> s + "~"

let mk (n: Int) =
    []
    |> build(n)
    |> headOf

let captured (n: Int) =
    (let r =
        let xs = build(n)([])
        in
            let g = countOf(xs)
            in
                if n % 2 == 0
                then mk(n)
                else g
    in
        given (u: Unit) -> r(u) + "w")

let viewing (n: Int) =
    (let r =
        let s = "text-" + Ashes.Text.fromInt(n * 1001)
        in
            let t = restOf(s)
            in
                let g = overText(t)
                in
                    if n % 2 == 0
                    then g
                    else mk(n)
    in
        given (u: Unit) -> r(u) + r(u))

let viewingHead (n: Int) =
    (let r =
        let xs = build(n)("last" :: [])
        in
            let t =
                match xs with
                    | x :: _ -> restOf(x + "-tail")
                    | [] -> "nil"
            in
                let g = overText(t)
                in
                    if n % 3 == 0
                    then countOf(xs)
                    else
                        if n % 3 == 1
                        then g
                        else mk(n)
    in
        given (u: Unit) -> r(u) + ".")

let calledHere (n: Int) =
    (let r =
        let xs = build(n)([])
        in
            let g = countOf(xs)
            in
                if n % 2 == 0
                then mk(n)
                else g
    in r(Unit) + r(Unit))

let recursive loop (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        let v = viewing(i % 4)
        in loop(i - 1)(acc + Ashes.Text.length(captured(i % 5)(Unit) + v(Unit) + viewingHead(i % 6)(Unit) + v(Unit) + calledHere(i % 4)))

let c2 = captured(2)

let c3 = captured(3)

let v2 = viewing(2)

let v3 = viewing(3)

let h3 = viewingHead(3)

let h4 = viewingHead(4)

let h5 = viewingHead(5)

let z = noise(1000)

c2(Unit) + " " + c3(Unit) + " " + v2(Unit) + " " + v3(Unit) + " " + h3(Unit) + " " + h4(Unit) + " " + h5(Unit) + " " + v2(Unit) + calledHere(2) + calledHere(3) + " " + Ashes.Text.fromInt(z + loop(500)(0)) + usedThunk(0) |> Ashes.IO.print
