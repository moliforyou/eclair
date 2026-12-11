# eclair

eclair is a chess app for playing against another player or the computer. This glossary defines the language shared by the game rules, the interface, and the tickets.

## Language

### Games and players

**Game**:
One contest between two **Players**, one playing White and the other Black.

**Player**:
A participant who controls one side of a **Game**. A **Player** can be human or the **Computer Opponent**.

**Player ID**:
The identifier that distinguishes **Players** in **Matchmaking** and identifies who controls each side of a **Game**.
_Avoid_: Account, user ID.

**Computer Opponent**:
The **Player** whose moves are chosen by eclair.

**Matchmaking**:
Pairing two distinct **Players** who are looking for an opponent and starting a **Game** between them.

### State of play

**Square**:
One location on the **Board**, identified by a file and rank, such as e4.
_Avoid_: Position.

**Board**:
The arrangement of pieces on the 64 **Squares**.

**Game State**:
The **Board** and the information needed to describe play at that point, including the **Side to Move**, castling rights, en passant availability, move counts, and **Game Status**. The same **Board** can have different legal moves in different states.
_Avoid_: Position.

**Side to Move**:
The colour whose turn it is in an ongoing **Game**.

**Game Status**:
Whether a **Game** is in progress, in check, or over by checkmate, stalemate, or draw.

### Moves

**Legal Target**:
A **Square** the piece on a selected **Square** can reach with a legal move in the current **Game State**.

**Promotion**:
The choice of queen, rook, bishop, or knight that replaces a pawn as part of its move to the last rank.

**Move History**:
The ordered record of moves already played in a **Game**.

**SAN**:
Standard Algebraic Notation, the conventional way to write a chess move relative to its **Game State**, such as `Nf3`, `exd5`, or `O-O`.

**Move Ledger**:
The on-screen **Move History** displayed in **SAN**.
