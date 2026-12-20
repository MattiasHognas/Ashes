// expect: 112
// A loop conses a tuple of a matched list head onto its unannotated accumulator; the
// accumulator's element type resolves only with that argument, so the cell is built in the
// arena and copied at the back edge. The head's duplicate is released after the copy.
type Sem =
    | SInt
    | SVar(Int)
    | SNamed(Int, Str, List(Sem))

let recursive pairUp quantified typeArguments reversed =
    match (quantified, typeArguments) with
        | ((variableId, _name) :: quantifiedTail, argument :: argumentTail) ->
            pairUp(
                quantifiedTail,
                argumentTail,
                (variableId, argument) :: reversed
            )
        | _ -> reversed

let recursive size s =
    match s with
        | SNamed(_, n, xs) -> Ashes.Text.byteLength(n) + sizes(xs)
        | _ -> 1
and sizes xs =
    match xs with
        | [] -> 0
        | x :: rest -> size(x) + sizes(rest)

let recursive total subst =
    match subst with
        | [] -> 0
        | (id, s) :: rest -> id + size(s) + total(rest)

let run i =
    (let typeArguments = [SNamed(i)("N" + Ashes.Text.fromInt(i))([SInt]), SInt]
    in
        let substitution = pairUp([(1, "a"), (2, "b")])(typeArguments)([])
        in total(substitution) + sizes(typeArguments))

let recursive loop i acc =
    if i == 0
    then acc
    else loop(i - 1)(acc + run(i))

0
|> loop(10)
|> Ashes.IO.print
