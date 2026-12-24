// expect: t0a t1a t40 # t2a t42 t42 # t43 t4a t43 # 2200
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

let op i =
    if i % 4 == 3
    then None
    else
        i
        |> mk
        |> Some

let chain i (st: Unit -> Str) =
    (let a0 =
        match op(i) with
            | Some(x) ->
                given (u: Unit) -> x(Unit) + "a"
            | None -> st
    in
        let a1 =
            if i > 1
            then a0
            else a0
        in
            let a2 =
                if i > 2
                then a1
                else a1
            in
                let a3 =
                    if i > 3
                    then a2
                    else a2
                in
                    let a4 =
                        if i > 4
                        then a3
                        else a3
                    in
                        let a5 =
                            if i > 5
                            then a4
                            else a4
                        in
                            let a6 =
                                if i > 6
                                then a5
                                else a5
                            in
                                let a7 =
                                    if i > 7
                                    then a6
                                    else a6
                                in
                                    let a8 =
                                        if i > 8
                                        then a7
                                        else a7
                                    in
                                        let a9 =
                                            if i > 9
                                            then a8
                                            else a8
                                        in
                                            let a10 =
                                                if i > 10
                                                then a9
                                                else a9
                                            in
                                                let a11 =
                                                    if i > 11
                                                    then a10
                                                    else a10
                                                in
                                                    let a12 =
                                                        if i > 12
                                                        then a11
                                                        else a11
                                                    in
                                                        let a13 =
                                                            if i > 13
                                                            then a12
                                                            else a12
                                                        in
                                                            let a14 =
                                                                if i > 14
                                                                then a13
                                                                else a13
                                                            in
                                                                let a15 =
                                                                    if i > 15
                                                                    then a14
                                                                    else a14
                                                                in
                                                                    let a16 =
                                                                        if i > 16
                                                                        then a15
                                                                        else a15
                                                                    in
                                                                        let a17 =
                                                                            if i > 17
                                                                            then a16
                                                                            else a16
                                                                        in
                                                                            let a18 =
                                                                                if i > 18
                                                                                then a17
                                                                                else a17
                                                                            in
                                                                                let a19 =
                                                                                    if i > 19
                                                                                    then a18
                                                                                    else a18
                                                                                in
                                                                                    let a20 =
                                                                                        if i > 20
                                                                                        then a19
                                                                                        else a19
                                                                                    in
                                                                                        let a21 =
                                                                                            if i > 21
                                                                                            then a20
                                                                                            else a20
                                                                                        in
                                                                                            let a22 =
                                                                                                if i > 22
                                                                                                then a21
                                                                                                else a21
                                                                                            in
                                                                                                let a23 =
                                                                                                    if i > 23
                                                                                                    then a22
                                                                                                    else a22
                                                                                                in
                                                                                                    let a24 =
                                                                                                        if i > 24
                                                                                                        then a23
                                                                                                        else a23
                                                                                                    in
                                                                                                        let a25 =
                                                                                                            if i > 25
                                                                                                            then a24
                                                                                                            else a24
                                                                                                        in
                                                                                                            let a26 =
                                                                                                                if i > 26
                                                                                                                then a25
                                                                                                                else a25
                                                                                                            in
                                                                                                                let a27 =
                                                                                                                    if i > 27
                                                                                                                    then a26
                                                                                                                    else a26
                                                                                                                in
                                                                                                                    let a28 =
                                                                                                                        if i > 28
                                                                                                                        then a27
                                                                                                                        else a27
                                                                                                                    in
                                                                                                                        let a29 =
                                                                                                                            if i > 29
                                                                                                                            then a28
                                                                                                                            else a28
                                                                                                                        in
                                                                                                                            let a30 =
                                                                                                                                if i > 30
                                                                                                                                then a29
                                                                                                                                else a29
                                                                                                                            in
                                                                                                                                let a31 =
                                                                                                                                    if i > 31
                                                                                                                                    then a30
                                                                                                                                    else a30
                                                                                                                                in
                                                                                                                                    let a32 =
                                                                                                                                        if i > 32
                                                                                                                                        then a31
                                                                                                                                        else a31
                                                                                                                                    in
                                                                                                                                        let a33 =
                                                                                                                                            if i > 33
                                                                                                                                            then a32
                                                                                                                                            else a32
                                                                                                                                        in
                                                                                                                                            let a34 =
                                                                                                                                                if i > 34
                                                                                                                                                then a33
                                                                                                                                                else a33
                                                                                                                                            in
                                                                                                                                                let a35 =
                                                                                                                                                    if i > 35
                                                                                                                                                    then a34
                                                                                                                                                    else a34
                                                                                                                                                in
                                                                                                                                                    let a36 =
                                                                                                                                                        if i > 36
                                                                                                                                                        then a35
                                                                                                                                                        else a35
                                                                                                                                                    in
                                                                                                                                                        let a37 =
                                                                                                                                                            if i > 37
                                                                                                                                                            then a36
                                                                                                                                                            else a36
                                                                                                                                                        in
                                                                                                                                                            let a38 =
                                                                                                                                                                if i > 38
                                                                                                                                                                then a37
                                                                                                                                                                else a37
                                                                                                                                                            in
                                                                                                                                                                let a39 =
                                                                                                                                                                    if i > 39
                                                                                                                                                                    then a38
                                                                                                                                                                    else a38
                                                                                                                                                                in
                                                                                                                                                                    let a40 =
                                                                                                                                                                        if i > 40
                                                                                                                                                                        then a39
                                                                                                                                                                        else a39
                                                                                                                                                                    in a40)

let shown i =
    (let st = mk(i + 40)
    in chain(i)(st)(Unit) + " " + chain(i + 1)(st)(Unit) + " " + st(Unit))

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(shown(i % 7)))

Ashes.IO.print(shown(0) + " # " + shown(2) + " # " + shown(3) + " # " + Ashes.Text.fromInt(rounds(0)(0)))
