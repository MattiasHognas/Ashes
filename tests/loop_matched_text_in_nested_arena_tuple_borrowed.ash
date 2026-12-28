// expect: used!|t1:t1,t2/t1:t1/t1:t1,t2|t4:t4,t5/t2.:w,t2/t2:t2,t3|t2:t2,t3/t2:t2,t2,t3/t2:t2,t3|t1:t1,t2/t1:t1/t1:t1,t2
// A loop keeping both parameters in the arena stores a text matched out of one in a tuple written
// inside the tuple the other becomes. The inner tuple borrows the text, as a tuple that is the whole
// parameter does.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let tx i = "t" + Ashes.Text.fromInt(i)

let mk i = (tx(i), [tx(i), tx(i + 1)])

let show v =
    match v with
        | (s, js) -> s + ":" + Ashes.Text.join(",")(js)

let finish st k =
    match k with
        | (a, f) -> show(st) + "/" + show(a) + "/" + f(1)

let first =
    (mk(2), given (j: Int) -> "k")

let recursive inArm i n st k =
    if i == n
    then finish(st)(k)
    else
        inArm(i + 1)(n)(st)((match st with
            | (s, js) -> (s, [s]), given (j: Int) -> show(st)))

let recursive inBranch i n st k =
    if i == n
    then finish(st)(k)
    else
        inBranch(i + 1)(n)(if i % 2 == 0
        then mk(i)
        else st)((match st with
            | (s, js) ->
                if i % 3 == 0
                then (s, s :: js)
                else (s + ".", ["w", s]), given (j: Int) -> show(st)))

let recursive inLet i n st k =
    if i == n
    then finish(st)(k)
    else
        let next =
            match st with
                | (s, js) ->
                    ((s, [s]), given (j: Int) -> show(st))
        in inLet(i + 1)(n)(st)(next)

let used =
    match storedThunks with
        | t :: _ -> t(Unit)
        | [] -> "none"

[used, inArm(0)(4)(mk(1))(first), inBranch(0)(5)(mk(1))(first), inBranch(0)(4)(mk(1))(first), inLet(0)(3)(mk(1))(first)]
|> Ashes.Text.join("|")
|> Ashes.IO.print
