// expect: 12345679 12345680 12345681,12345681,k 12345682 12345683;12345683,12345683; over 12345684 12345685 12345686 123456875 12345688/0 12345689 12345690 12345691 12345692 12345693 12345694,12345694,k 12345696/0 0|123456790 123456800 123456810,123456810,k 123456820 123456830;123456830,123456830; over 123456840 123456850 123456860 1234568705 123456880/1 123456890 123456900,odd 12345691 100001 123456930 123456940,123456940,k 12345696/0 0|123456790123456789101112131415161718192021222324252627282930313233343536373839 123456800123456789101112131415161718192021222324252627282930313233343536373839 123456810123456789101112131415161718192021222324252627282930313233343536373839,123456810123456789101112131415161718192021222324252627282930313233343536373839,k 123456820123456789101112131415161718192021222324252627282930313233343536373839 123456830123456789101112131415161718192021222324252627282930313233343536373839;123456830123456789101112131415161718192021222324252627282930313233343536373839,123456830123456789101112131415161718192021222324252627282930313233343536373839; over 123456840123456789101112131415161718192021222324252627282930313233343536373839 123456850123456789101112131415161718192021222324252627282930313233343536373839 123456860123456789101112131415161718192021222324252627282930313233343536373839 1234568701234567891011121314151617181920212223242526272829303132333435363738395 123456880123456789101112131415161718192021222324252627282930313233343536373839/40 123456890123456789101112131415161718192021222324252627282930313233343536373839 123456900123456789101112131415161718192021222324252627282930313233343536373839 123456910123456789101112131415161718192021222324252627282930313233343536373839 100001 123456930123456789101112131415161718192021222324252627282930313233343536373839 123456940123456789101112131415161718192021222324252627282930313233343536373839,123456940123456789101112131415161718192021222324252627282930313233343536373839,k 123456960123456789101112131415161718192021222324252627282930313233343536373839/40 0
// A loop answers, at its exit, a value a let or a tuple bound earlier in the round over a text
// matched out of the loop's parameter: the answer keeps the text the exit's release of the
// parameter would take with it.
type R =
    | Name(Str)
    | Two(Str, List(Str))
    | Over(Maybe(Str))

let recursive cells n acc =
    if n == 0
    then acc
    else
        cells(n - 1)(Name(Ashes.Text.fromInt(n + 100000)) :: acc)

let recursive joined (xs: List(Str)) (acc: Str) =
    match xs with
        | [] -> acc
        | x :: rest -> joined(rest)(acc + "," + x)

let show a =
    match a with
        | Name(s) -> s
        | Two(s, js) -> s + joined(js)("")
        | Over(Some(s)) -> "over " + s
        | Over(None) -> "none"

let recursive showAll xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> showAll(rest)(acc + show(x) + ";")

let next (r: Str) (i: Int) = r + Ashes.Text.fromInt(i)

let recursive cell i n last =
    match last with
        | (r, _) ->
            let w = (Name(r), i)
            in
                if i == n
                then
                    match w with
                        | (a, _) -> a
                else cell(i + 1)(n)((next(r)(i), cells(1)([])))

let recursive named i n last =
    match last with
        | (r, _) ->
            let w = Name(r)
            in
                if i == n
                then w
                else named(i + 1)(n)((next(r)(i), cells(1)([])))

let recursive inline i n last =
    match last with
        | (r, _) ->
            if i == n
            then
                match (i, Two(r)([r, "k"])) with
                    | (_, a) -> a
            else inline(i + 1)(n)((next(r)(i), cells(1)([])))

let recursive outOfList i n last =
    match last with
        | (r, _) ->
            if i == n
            then
                match [Name(r)] with
                    | a :: _ -> a
                    | [] -> Name("none")
            else outOfList(i + 1)(n)((next(r)(i), cells(1)([])))

let recursive list i n last =
    match last with
        | (r, _) ->
            let w = ([Name(r), Two(r)([r])], i)
            in
                if i == n
                then
                    match w with
                        | (a, _) -> a
                else list(i + 1)(n)((next(r)(i), cells(1)([])))

let recursive nested i n last =
    match last with
        | (r, _) ->
            let w = ((Over(Some(r)), i), i)
            in
                if i == n
                then
                    match w with
                        | ((a, _), _) -> a
                else nested(i + 1)(n)((next(r)(i), cells(1)([])))

let recursive text i n last =
    match last with
        | (r, _) ->
            let w = (r, i)
            in
                if i == n
                then
                    match w with
                        | (a, _) -> a
                else text(i + 1)(n)((next(r)(i), cells(1)([])))

let recursive textOfCell i n last =
    match last with
        | (r, _) ->
            let w = (Name(r), i)
            in
                if i == n
                then
                    match w with
                        | (Name(a), _) -> a
                        | _ -> "none"
                else textOfCell(i + 1)(n)((next(r)(i), cells(1)([])))

let recursive closure i n last =
    match last with
        | (r, _) ->
            let w =
                (given (u: Int) -> r + Ashes.Text.fromInt(u), i)
            in
                if i == n
                then
                    match w with
                        | (f, _) -> f
                else closure(i + 1)(n)((next(r)(i), cells(1)([])))

let recursive pair i n last =
    match last with
        | (r, _) ->
            let w = (Name(r), i)
            in
                if i == n
                then w
                else pair(i + 1)(n)((next(r)(i), cells(1)([])))

let recursive underLet i n last =
    match last with
        | (r, _) ->
            let w = (Name(r), i)
            in
                if i == n
                then
                    let out =
                        match w with
                            | (a, _) -> a
                    in out
                else underLet(i + 1)(n)((next(r)(i), cells(1)([])))

let recursive underIf i n last =
    match last with
        | (r, inner) ->
            let w = (Name(r), i)
            in
                match w with
                    | (a, k) ->
                        if i == n
                        then
                            if k % 2 == 0
                            then a
                            else Two(r)(["odd"])
                        else underIf(i + 1)(n)((next(r)(i), cells(1)([])))

let recursive held i n last kept =
    match last with
        | (r, _) ->
            let w = Name(r)
            in
                if i == n
                then
                    if i % 2 == 0
                    then w
                    else kept
                else held(i + 1)(n)((next(r)(i), cells(1)([])))(w)

let recursive ownCell i n last =
    match last with
        | (r, inner) ->
            let w = (Name(r), inner)
            in
                if i == n
                then
                    match w with
                        | (a, b :: _) -> b
                        | (a, []) -> a
                else ownCell(i + 1)(n)((next(r)(i), cells(1)([])))

let recursive textPair i n last =
    match last with
        | (r, _) ->
            let w = (r, i)
            in
                if i == n
                then w
                else textPair(i + 1)(n)((next(r)(i), cells(1)([])))

let recursive listPair i n last =
    match last with
        | (r, _) ->
            let w = ([r, "k"], r)
            in
                if i == n
                then w
                else listPair(i + 1)(n)((next(r)(i), cells(1)([])))

let recursive tuples i n last kept =
    match last with
        | (r, _) ->
            let w = (r, i)
            in
                if i == n
                then
                    if i % 2 == 0
                    then w
                    else kept
                else tuples(i + 1)(n)((next(r)(i), cells(1)([])))(w)

let recursive churn n acc =
    if n == 0
    then acc
    else
        churn(n - 1)((acc + Ashes.Text.byteLength(joined([Ashes.Text.fromInt(n + 7000000), "pad"])(""))) % 1000)

let start (k: Int) = (Ashes.Text.fromInt(k + 12345678), [])

let all (n: Int) =
    (let a =
        1
        |> start
        |> cell(0)(n)
    in
        let b =
            2
            |> start
            |> named(0)(n)
        in
            let c =
                3
                |> start
                |> inline(0)(n)
            in
                let d =
                    4
                    |> start
                    |> outOfList(0)(n)
                in
                    let e =
                        5
                        |> start
                        |> list(0)(n)
                    in
                        let f =
                            6
                            |> start
                            |> nested(0)(n)
                        in
                            let g =
                                7
                                |> start
                                |> text(0)(n)
                            in
                                let h =
                                    8
                                    |> start
                                    |> textOfCell(0)(n)
                                in
                                    let k =
                                        9
                                        |> start
                                        |> closure(0)(n)
                                    in
                                        let p =
                                            10
                                            |> start
                                            |> pair(0)(n)
                                        in
                                            let q =
                                                11
                                                |> start
                                                |> underLet(0)(n)
                                            in
                                                let s =
                                                    12
                                                    |> start
                                                    |> underIf(0)(n)
                                                in
                                                    let t =
                                                        held(0)(n)(start(13))(Name("first"))
                                                    in
                                                        let v =
                                                            14
                                                            |> start
                                                            |> ownCell(0)(n)
                                                        in
                                                            let z = churn(500)(0)
                                                            in
                                                                Ashes.Text.join(" ")([show(a), show(b), show(c), show(d), showAll(e)(""), show(f), g, h, k(5), match p with
                                                                    | (x, y) -> show(x) + "/" + Ashes.Text.fromInt(y), show(q), show(s), show(t), show(v), match 15
                                                                |> start
                                                                |> textPair(0)(n) with
                                                                    | (x, _) -> x, match 16
                                                                |> start
                                                                |> listPair(0)(n) with
                                                                    | (xs, y) -> joined(xs)(y), match tuples(0)(n)(start(18))(("three", 3)) with
                                                                    | (x, y) -> x + "/" + Ashes.Text.fromInt(y), Ashes.Text.fromInt(z)]))

Ashes.IO.print(all(0) + "|" + all(1) + "|" + all(40))
