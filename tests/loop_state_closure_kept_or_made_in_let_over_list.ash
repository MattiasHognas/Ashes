// expect: t1;t9;t900/t902/k0;t2/t900/t900;t2/t2/t2;t2/t2/t2;t8/t8/t8;t6,t6,t4,t4,t3,t1,t1;t50;t3;t53;t700;t3;t700;t700t700;t3t3;t700t700;t700
// A loop's closure state is kept in one arm and made in the other over a text matched out of a list the
// arm's let holds. The let takes a reference of its own to its closure behind the list's release, and the
// join of the two arms left that reference behind.
let tx i = "t" + Ashes.Text.fromInt(i)

let recursive churn n i acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(i)(tx(i + n) :: acc)

let ls i =
    if i % 5 == 4
    then []
    else churn(3)(i)([])

let mk i =
    (let s = tx(i)
    in
        given (u: Unit) -> s)

let show v = v(Unit)

let recursive chosen i n st =
    if i == n
    then show(st)
    else
        chosen(i + 1)(n)(if i % 3 == 1
        then st
        else
            let w = ls(i)
            in
                match w with
                    | s :: _ ->
                        let x =
                            given (u: Unit) -> s
                        in
                            let y = x(Unit)
                            in
                                given (u: Unit) -> y
                    | [] -> st)

let recursive paired i n st k =
    if i == n
    then
        match k with
            | (a, f) -> show(st) + "/" + show(a) + "/" + f(1)
    else
        paired(i + 1)(n)(match i % 3 with
            | 0 ->
                let w = ls(i)
                in
                    match w with
                        | _ :: s :: _ ->
                            let x =
                                given (u: Unit) -> s
                            in
                                let y = x(Unit)
                                in
                                    given (u: Unit) -> y
                        | _ -> st
            | 1 -> st
            | _ -> mk(i))((let s = st(Unit)
        in
            given (u: Unit) -> s, given (j: Int) -> show(st)))

let recursive gathered i n st acc =
    if i == n
    then st :: acc
    else
        let g =
            if i == 1
            then st
            else
                let w = ls(i)
                in
                    match w with
                        | s :: _ ->
                            let x =
                                given (u: Unit) -> s
                            in
                                let y = x(Unit)
                                in
                                    given (u: Unit) -> y
                        | [] -> st
        in gathered(i + 1)(n)(g)(g :: acc)

let recursive left i n st =
    if i == n
    then
        if i == 1
        then st
        else
            let w = ls(i)
            in
                match w with
                    | s :: _ ->
                        let x =
                            given (u: Unit) -> s
                        in
                            let y = x(Unit)
                            in
                                given (u: Unit) -> y
                    | [] -> st
    else
        i + 50
        |> mk
        |> left(i + 1)(n)

let pick i st =
    if i == 1
    then st
    else
        let w = ls(i)
        in
            match w with
                | s :: _ ->
                    let x =
                        given (u: Unit) -> s
                    in
                        let y = x(Unit)
                        in
                            given (u: Unit) -> y
                | [] -> st

let read i st =
    (let g =
        if i == 1
        then st
        else
            let w = ls(i)
            in
                match w with
                    | s :: _ ->
                        let x =
                            given (u: Unit) -> s
                        in
                            let y = x(Unit)
                            in
                                given (u: Unit) -> y
                    | [] -> st
    in show(g) + show(g))

let pair n =
    paired(0)(n)(mk(900))((mk(902), given (j: Int) -> "k0"))

let words fs =
    fs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join(",")

let held = mk(700)

[900
|> mk
|> chosen(0)(1), chosen(0)(11)(held), pair(0), pair(1), pair(2), pair(3), pair(11), []
|> gathered(0)(6)(held)
|> words, held
|> left(0)(1)
|> show, held
|> left(0)(2)
|> show, held
|> left(0)(4)
|> show, held
|> pick(1)
|> show, held
|> pick(2)
|> show, held
|> pick(4)
|> show, read(1)(held), read(2)(held), read(4)(held), show(held)]
|> Ashes.Text.join(";")
|> Ashes.IO.print
