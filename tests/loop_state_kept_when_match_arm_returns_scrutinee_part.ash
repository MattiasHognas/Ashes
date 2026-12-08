// expect: c1c2c3c4c5 c1c2c3c4c5 c1c2c3c4c5 c1c2c3c4c5 1000
type Frame =
    | slots: List(Int)
    | cached: Maybe(Str)

type Tco =
    | frame: Maybe(Frame)
    | count: Int

let mkState (k: Int) = Tco(frame = Some(Frame(slots = [1, 2, k], cached = Some("c" + Ashes.Text.fromInt(k)))), count = k)

let recursive render (xs: List(Maybe(Str))) (acc: Str) =
    match xs with
        | [] -> acc
        | Some(s) :: rest -> render(rest)(acc + s)
        | None :: rest -> render(rest)(acc + "-")

let recursive loopA (n: Int) (kept: List(Maybe(Str))) =
    if n == 0
    then kept
    else
        let state = mkState(n)
        in
            let first =
                match state.frame with
                    | None -> None
                    | Some(frame) -> frame.cached
            in loopA(n - 1)(first :: kept)

let recursive loopB (n: Int) (kept: List(Maybe(Str))) =
    if n == 0
    then kept
    else
        let state = mkState(n)
        in
            let first =
                match state.frame with
                    | None -> None
                    | Some(frame) ->
                        let c = frame.cached
                        in c
            in loopB(n - 1)(first :: kept)

let recursive loopC (n: Int) (kept: List(Maybe(Frame))) =
    if n == 0
    then kept
    else
        let state = mkState(n)
        in
            let first =
                match state with
                    | Tco { frame = fr } -> fr
            in loopC(n - 1)(first :: kept)

let recursive loopD (n: Int) (kept: List(Maybe(Frame))) =
    if n == 0
    then kept
    else
        let state = mkState(n)
        in
            let first =
                match state.frame with
                    | None -> None
                    | Some(_) as whole -> whole
            in loopD(n - 1)(first :: kept)

let recursive frames (xs: List(Maybe(Frame))) (acc: Str) =
    match xs with
        | [] -> acc
        | Some(f) :: rest -> frames(rest)(acc + render([f.cached])(""))
        | None :: rest -> frames(rest)(acc + "-")

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("x" + Ashes.Text.fromInt(n) :: acc)

let a = loopA(5)([])

let b = loopB(5)([])

let c = loopC(5)([])

let d = loopD(5)([])

let z = churn(1000)([])

Ashes.IO.print(render(a)("") + " " + render(b)("") + " " + frames(c)("") + " " + frames(d)("") + " " + Ashes.Text.fromInt(z))
