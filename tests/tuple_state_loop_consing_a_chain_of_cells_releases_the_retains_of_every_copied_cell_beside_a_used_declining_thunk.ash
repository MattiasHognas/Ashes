// expect: used! 0/0/0/1000 0/0/0/1000 0/0/0/1000 0/0/0/1000/0 | 2/5/3/1000 2/6/2/1000 2/5/2/1000 2/4/2/1000/0 | 3/10/6/1000 3/12/4/1000 4/10/4/1000 3/8/4/1000/4 | 532/2022/900/1000 532/2322/600/1000 770/1992/600/1000 532/1722/600/1000/1716
// A loop threads a tuple of two lists: one rebuilt by a call, the other consed onto with a chain of
// two or three cells (`w :: "m" :: w :: acc`). The successor tuple is built on the
// reference-counted heap and the chain in the arena; the copy copies every arena cell of the chain,
// so the retains the inner cells took of their heads and of the list's tail are released behind
// the copy as the outer cell's are. Fresh, literal and walked heads, 0, 1, 2 and 300 iterations,
// read after 1,000 further allocations.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive bump k xs =
    match xs with
        | [] -> ["s" + Ashes.Text.fromInt(k)]
        | x :: rest ->
            if Ashes.Text.byteLength(x) == k
            then x + "!" :: rest
            else x :: bump(k)(rest)

let recursive churn n acc =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive mk n acc =
    if n == 0
    then acc
    else mk(n - 1)("w" + Ashes.Text.fromInt(n % 91) :: acc)

let recursive total xs t =
    match xs with
        | [] -> t
        | x :: rest -> total(rest)(t + Ashes.Text.byteLength(x))

let recursive walked ws state =
    match state with
        | (xs, acc) ->
            match ws with
                | [] -> state
                | w :: rest ->
                    walked(rest)((bump(Ashes.Text.byteLength(w))(xs), w :: "m" :: w :: acc))

let recursive fresh ws state =
    match state with
        | (xs, acc) ->
            match ws with
                | [] -> state
                | w :: rest ->
                    fresh(rest)((bump(Ashes.Text.byteLength(w))(xs), w + "1" :: w + "2" :: acc))

let recursive counted i state =
    match state with
        | (xs, acc) ->
            if i == 0
            then (xs, acc)
            else counted(i - 1)((bump(i % 37)(xs), "a" + Ashes.Text.fromInt(i) :: "lit" :: acc))

let recursive kept ws state =
    match state with
        | (xs, acc, keep) ->
            match ws with
                | [] -> state
                | w :: rest ->
                    kept(rest)((bump(Ashes.Text.byteLength(w))(xs), w :: w :: acc, acc))

let show pair =
    match pair with
        | (xs, acc) ->
            let c = churn(1000)([])
            in
                Ashes.Text.fromInt(total(xs)(0)) + "/" + Ashes.Text.fromInt(total(acc)(0)) + "/" + Ashes.Text.fromInt(Ashes.Collection.List.length(acc)) + "/" + Ashes.Text.fromInt(c)

let showKept triple =
    match triple with
        | (xs, acc, keep) ->
            show((xs, acc)) + "/" + Ashes.Text.fromInt(total(keep)(0))

let run n =
    (let ws = mk(n)([])
    in
        show(walked(ws)(([], []))) + " " + show(fresh(ws)(([], []))) + " " + show(counted(n)(([], []))) + " " + showKept(kept(ws)(([], [], []))))

Ashes.IO.print(usedThunk(Unit) + " " + run(0) + " | " + run(1) + " | " + run(2) + " | " + run(300))
